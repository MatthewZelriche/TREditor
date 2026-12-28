using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

internal readonly record struct FaceHighlightVisual(
    HalfEdgeMesh Mesh,
    FaceID Face,
    Transform3D Transform
);

internal readonly record struct VertexHighlightVisual(
    Guid MeshId,
    ulong ComponentId,
    Vector3 Position,
    bool Active
);

class EditorVisualService : IDisposable
{
    private sealed class MeshEdgeVisuals(MultiMeshInstance3D instance)
    {
        public MultiMeshInstance3D Instance { get; } = instance;
        public Dictionary<ulong, int> Indices { get; } = [];
        public HashSet<ulong> ActiveEdges { get; } = [];
    }

    private sealed class FaceHighlightGeometry(TriangulatedMesh triangulated)
    {
        private readonly Vector3[] _vertices = triangulated.Vertices;
        private readonly int[] _indices = triangulated.Indices;
        private readonly ulong[] _triangleFaceIds = triangulated.TriangleFaceIds;
        private Dictionary<ulong, (int Start, int Count)>? _faceRanges;

        public ArrayMesh? CreateOverlay(ReadOnlySpan<ulong> selectedFaces)
        {
            Dictionary<ulong, (int Start, int Count)> ranges = _faceRanges ??= BuildFaceRanges();
            int vertexCount = 0;
            foreach (ulong faceId in selectedFaces)
            {
                vertexCount += ranges.GetValueOrDefault(faceId).Count;
            }

            Vector3[] vertices = new Vector3[vertexCount];
            int vertex = 0;
            foreach (ulong faceId in selectedFaces)
            {
                // Faces without triangles have no highlight geometry.
                (int start, int count) = ranges.GetValueOrDefault(faceId);
                foreach (int index in _indices.AsSpan(start, count))
                {
                    vertices[vertex++] = _vertices[index];
                }
            }

            return CreatePositionMesh(Mesh.PrimitiveType.Triangles, vertices);
        }

        private Dictionary<ulong, (int Start, int Count)> BuildFaceRanges()
        {
            Dictionary<ulong, (int Start, int Count)> ranges = [];
            // Triangulate emits each face's triangles consecutively.
            for (int start = 0; start < _triangleFaceIds.Length; )
            {
                ulong faceId = _triangleFaceIds[start];
                int end = start + 1;
                while (end < _triangleFaceIds.Length && _triangleFaceIds[end] == faceId)
                {
                    end++;
                }

                ranges.Add(faceId, (start * 3, (end - start) * 3));
                start = end;
            }

            return ranges;
        }
    }

    private readonly record struct ComponentHighlightKey(Guid MeshId, ulong ComponentId);

    private readonly record struct ComponentHighlightEntry(int Index, bool Active);

    private const string ComponentHighlightShaderPath =
        "res://src/services/viewport/editor_visuals/ComponentHighlight.gdshader";
    private const float ComponentHighlightCullMargin = 1_000f;

    private static readonly Color MutedComponentColor = new(0.20f, 0.55f, 1.00f, 0.75f);
    private static readonly Color ActiveComponentColor = new(1f, 0.65f, 0.05f, 0.9f);

    private readonly Node3D _visualRoot;
    private readonly ViewportVisualLayers _viewportLayers;
    private readonly TransformGizmoVisuals _transformGizmos;
    private Node3D? _meshGhost;
    private Node3D? _componentHighlights;
    private MeshInstance3D? _faceHover;
    private MultiMesh? _vertexHighlightMultiMesh;
    private readonly Dictionary<
        ComponentHighlightKey,
        ComponentHighlightEntry
    > _componentHighlightEntries = [];

    private readonly Dictionary<Guid, FaceHighlightGeometry> _faceGeometry = [];
    private readonly Dictionary<Guid, MeshEdgeVisuals> _meshEdges = [];
    private Func<Guid, ulong, bool>? _isEdgeActive;
    private int _activeVertexCount;
    private int _activeEdgeCount;

    internal int ActiveComponentHighlightCount => _activeVertexCount + _activeEdgeCount;

    public event Action<Transform3D, bool>? TransformGizmoBegin
    {
        add => _transformGizmos.TransformBegin += value;
        remove => _transformGizmos.TransformBegin -= value;
    }

    public event Action<Transform3D>? TransformGizmoChanged
    {
        add => _transformGizmos.TransformChanged += value;
        remove => _transformGizmos.TransformChanged -= value;
    }

    public event Action<bool>? TransformGizmoEnd
    {
        add => _transformGizmos.TransformEnd += value;
        remove => _transformGizmos.TransformEnd -= value;
    }

    public event Action? TransformGizmoCanceled
    {
        add => _transformGizmos.TransformCanceled += value;
        remove => _transformGizmos.TransformCanceled -= value;
    }

    private readonly StandardMaterial3D _ghostFillMaterial = new()
    {
        AlbedoColor = new Color(0.055f, 0.065f, 0.085f),
        Transparency = BaseMaterial3D.TransparencyEnum.Disabled,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        DisableFog = true,
    };

    private readonly StandardMaterial3D _ghostWireMaterial = new()
    {
        AlbedoColor = new Color(1.0f, 0.82f, 0.12f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        NoDepthTest = true,
        DisableFog = true,
    };

    private readonly StandardMaterial3D _faceHighlightMaterial = CreateFaceHighlightMaterial(0.4f);
    private readonly StandardMaterial3D _faceHoverMaterial = CreateFaceHighlightMaterial(0.25f);

    private readonly ShaderMaterial _vertexHighlightMaterial;
    private readonly ShaderMaterial _edgeHighlightMaterial;

    private readonly SphereMesh _vertexHighlightMesh = new()
    {
        Radius = 1f,
        Height = 2f,
        RadialSegments = 12,
        Rings = 6,
    };

    private readonly CylinderMesh _edgeHighlightMesh = new()
    {
        TopRadius = 1f,
        BottomRadius = 1f,
        Height = 1f,
        RadialSegments = 8,
        Rings = 1,
    };

    public EditorVisualService(Node3D visualRoot, MainViewportArea viewportArea)
    {
        _visualRoot = visualRoot;
        _viewportLayers = new ViewportVisualLayers(viewportArea);
        _transformGizmos = new TransformGizmoVisuals(_viewportLayers);

        Shader shader = GD.Load<Shader>(ComponentHighlightShaderPath);
        _vertexHighlightMaterial = CreateComponentHighlightMaterial(shader, preserveYAxis: false);
        _edgeHighlightMaterial = CreateComponentHighlightMaterial(shader, preserveYAxis: true);
    }

    public void ShowTransformGizmos(Transform3D pivot, TransformSpace space)
    {
        _transformGizmos.Show(pivot, space);
    }

    public void HideTransformGizmos()
    {
        _transformGizmos.Hide();
    }

    public void SetTransformGizmoMode(TransformMode mode)
    {
        _transformGizmos.SetMode(mode);
    }

    public bool HandleTransformGizmoInput(SubViewport viewport, InputEvent @event)
    {
        return _transformGizmos.HandleInput(viewport, @event);
    }

    public void CancelTransformGizmoDrag()
    {
        _transformGizmos.CancelDrag();
    }

    public void CreateMeshGhost(HalfEdgeMesh source, Transform3D transform)
    {
        Node3D ghost = new();
        ghost.AddChild(
            new MeshInstance3D
            {
                Name = "Fill",
                Mesh = source.Triangulate().ToArrayMesh(),
                MaterialOverride = _ghostFillMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            }
        );
        ghost.AddChild(CreateWireInstance(BuildWireMesh(source)));
        ReplaceMeshGhost(ghost, transform);
    }

    public void CreatePlanarWireGhost(HalfEdgeMesh source, Transform3D transform)
    {
        Node3D ghost = new();
        ghost.AddChild(CreateWireInstance(BuildPlanarWireMesh(source)));
        ReplaceMeshGhost(ghost, transform);
    }

    public void ClearMeshGhost()
    {
        if (_meshGhost is null)
        {
            return;
        }

        _meshGhost.Visible = false;
        _visualRoot.RemoveChild(_meshGhost);
        _meshGhost.QueueFree();
        _meshGhost = null;
    }

    public void UpdateFaceHighlightGeometry(Guid meshId, TriangulatedMesh triangulated) =>
        _faceGeometry[meshId] = new FaceHighlightGeometry(triangulated);

    public void RemoveFaceHighlightGeometry(Guid meshId) => _faceGeometry.Remove(meshId);

    public void ShowMeshFaces(Document document, IEnumerable<MeshSelectionGroup> groups)
    {
        ClearComponentHighlights();
        Node3D? root = null;
        foreach (MeshSelectionGroup group in groups)
        {
            FaceHighlightGeometry geometry = _faceGeometry[group.MeshId];
            if (geometry.CreateOverlay(group.ComponentIds.AsSpan()) is not { } mesh)
            {
                continue;
            }

            root ??= new Node3D { Name = "FaceHighlights" };
            root.AddChild(
                CreateFaceHighlight(
                    $"FaceHighlight_{group.MeshId:N}",
                    mesh,
                    document.GetMeshTransform(group.MeshId),
                    _faceHighlightMaterial
                )
            );
        }

        if (root is null)
        {
            return;
        }

        _visualRoot.AddChild(root);
        _componentHighlights = root;
    }

    public void ShowFaceHover(FaceHighlightVisual? highlight)
    {
        if (_faceHover is not null)
        {
            _visualRoot.RemoveChild(_faceHover);
            _faceHover.QueueFree();
            _faceHover = null;
        }

        if (highlight is { } face)
        {
            _faceHover = CreateFaceHighlight(
                "FaceHighlightHover",
                face.Mesh.Triangulate(face.Face).ToArrayMesh(),
                face.Transform,
                _faceHoverMaterial
            );
            _visualRoot.AddChild(_faceHover);
        }
    }

    private static StandardMaterial3D CreateFaceHighlightMaterial(float opacity) =>
        new()
        {
            AlbedoColor = new Color(ActiveComponentColor, opacity),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableFog = true,
        };

    private static MeshInstance3D CreateFaceHighlight(
        string name,
        ArrayMesh? mesh,
        Transform3D transform,
        StandardMaterial3D material
    ) =>
        new()
        {
            Name = name,
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = transform,
        };

    public void ShowMeshVertices(Document document, Func<Guid, ulong, bool>? isActive = null)
    {
        List<VertexHighlightVisual> highlights = [];
        foreach ((Guid meshId, DocumentMesh documentMesh) in document.GetMeshes())
        {
            HalfEdgeMesh mesh = documentMesh.Mesh;
            for (int index = 0; index < mesh.VertexCount; index++)
            {
                VertexID vertex = mesh.GetVertexAt(index);
                highlights.Add(
                    new VertexHighlightVisual(
                        meshId,
                        vertex.Value,
                        documentMesh.Transform * mesh.GetVertexPosition(vertex),
                        isActive?.Invoke(meshId, vertex.Value) == true
                    )
                );
            }
        }
        ShowVertexHighlights(highlights);
    }

    public void UpdateMeshEdges(Guid meshId, HalfEdgeMesh mesh, Transform3D transform)
    {
        if (mesh.EdgeCount == 0)
        {
            RemoveMeshEdges(meshId);
            return;
        }

        if (!_meshEdges.TryGetValue(meshId, out MeshEdgeVisuals? visuals))
        {
            visuals = new(
                CreateMultiMeshInstance(
                    $"MeshEdges_{meshId:N}",
                    CreateMultiMesh(_edgeHighlightMesh, mesh.EdgeCount),
                    _edgeHighlightMaterial
                )
            );
            _visualRoot.AddChild(visuals.Instance);
            _meshEdges.Add(meshId, visuals);
        }
        else
        {
            _activeEdgeCount -= visuals.ActiveEdges.Count;
            visuals.ActiveEdges.Clear();
            visuals.Indices.Clear();
        }

        MultiMesh multiMesh = visuals.Instance.Multimesh;
        if (multiMesh.InstanceCount != mesh.EdgeCount)
        {
            multiMesh.InstanceCount = mesh.EdgeCount;
        }

        int index = 0;
        foreach (MeshEdge edge in mesh.Edges())
        {
            (VertexID first, VertexID second) = mesh.GetVertices(edge);
            multiMesh.SetInstanceTransform(
                index,
                CreateEdgeTransform(
                    transform * mesh.GetVertexPosition(first),
                    transform * mesh.GetVertexPosition(second)
                )
            );
            visuals.Indices.Add(edge.Id, index);
            bool active = _isEdgeActive?.Invoke(meshId, edge.Id) == true;
            if (active)
            {
                visuals.ActiveEdges.Add(edge.Id);
                _activeEdgeCount++;
            }
            SetEdgeHighlightVisual(multiMesh, index, active);
            index++;
        }
    }

    public void RemoveMeshEdges(Guid meshId)
    {
        if (_meshEdges.Remove(meshId, out MeshEdgeVisuals? visuals))
        {
            _activeEdgeCount -= visuals.ActiveEdges.Count;
            _visualRoot.RemoveChild(visuals.Instance);
            visuals.Instance.QueueFree();
        }
    }

    public void ShowEdgeHighlights(Func<Guid, ulong, bool> isActive)
    {
        ClearVertexAndFaceHighlights();
        _isEdgeActive = isActive;
        foreach ((Guid meshId, MeshEdgeVisuals visuals) in _meshEdges)
        {
            foreach (ulong edgeId in visuals.Indices.Keys)
            {
                SetEdgeHighlightActive(visuals, edgeId, isActive(meshId, edgeId));
            }
        }
    }

    public void ShowVertexHighlights(IEnumerable<VertexHighlightVisual> highlights)
    {
        ClearComponentHighlights();
        List<VertexHighlightVisual> visuals = [.. highlights];
        if (visuals.Count == 0)
        {
            return;
        }

        MultiMesh multiMesh = CreateMultiMesh(_vertexHighlightMesh, visuals.Count);
        Node3D root = new() { Name = "VertexHighlights" };
        root.AddChild(
            CreateMultiMeshInstance("VertexHighlight", multiMesh, _vertexHighlightMaterial)
        );
        _visualRoot.AddChild(root);
        _componentHighlights = root;
        _vertexHighlightMultiMesh = multiMesh;

        for (int index = 0; index < visuals.Count; index++)
        {
            VertexHighlightVisual visual = visuals[index];
            _componentHighlightEntries.Add(
                new ComponentHighlightKey(visual.MeshId, visual.ComponentId),
                new ComponentHighlightEntry(index, visual.Active)
            );
            multiMesh.SetInstanceTransform(index, CreateVertexTransform(visual.Position));
            SetVertexHighlightVisual(multiMesh, index, visual.Active);
            _activeVertexCount += visual.Active ? 1 : 0;
        }
    }

    public void SetComponentHighlightActive(
        SelectionMode mode,
        Guid meshId,
        ulong componentId,
        bool active
    )
    {
        if (mode == SelectionMode.Edge)
        {
            if (
                _isEdgeActive is not null
                && _meshEdges.TryGetValue(meshId, out MeshEdgeVisuals? visuals)
                && visuals.Indices.ContainsKey(componentId)
            )
            {
                SetEdgeHighlightActive(visuals, componentId, active);
            }
            return;
        }

        ComponentHighlightKey key = new(meshId, componentId);
        if (
            !_componentHighlightEntries.TryGetValue(key, out ComponentHighlightEntry entry)
            || entry.Active == active
        )
        {
            return;
        }

        SetVertexHighlightVisual(_vertexHighlightMultiMesh!, entry.Index, active);
        _componentHighlightEntries[key] = entry with { Active = active };
        _activeVertexCount += active ? 1 : -1;
    }

    private void SetEdgeHighlightActive(MeshEdgeVisuals visuals, ulong edgeId, bool active)
    {
        bool changed = active
            ? visuals.ActiveEdges.Add(edgeId)
            : visuals.ActiveEdges.Remove(edgeId);
        if (!changed)
        {
            return;
        }

        SetEdgeHighlightVisual(visuals.Instance.Multimesh, visuals.Indices[edgeId], active);
        _activeEdgeCount += active ? 1 : -1;
    }

    private static void SetVertexHighlightVisual(MultiMesh multiMesh, int index, bool active)
    {
        SetHighlightVisual(
            multiMesh,
            index,
            active,
            active
                ? ComponentSelectionMetrics.ActiveVertexRadiusPixels
                : ComponentSelectionMetrics.MutedVertexRadiusPixels
        );
    }

    private static void SetEdgeHighlightVisual(MultiMesh multiMesh, int index, bool active)
    {
        SetHighlightVisual(
            multiMesh,
            index,
            active,
            active
                ? ComponentSelectionMetrics.ActiveEdgeRadiusPixels
                : ComponentSelectionMetrics.MutedEdgeRadiusPixels
        );
    }

    private static void SetHighlightVisual(
        MultiMesh multiMesh,
        int index,
        bool active,
        float radius
    )
    {
        multiMesh.SetInstanceCustomData(index, new Color(radius, 0f, 0f, 0f));
        multiMesh.SetInstanceColor(index, active ? ActiveComponentColor : MutedComponentColor);
    }

    private static Transform3D CreateVertexTransform(Vector3 position)
    {
        return new Transform3D(Basis.Identity, position);
    }

    private static MultiMesh CreateMultiMesh(Mesh mesh, int instanceCount)
    {
        MultiMesh multiMesh = new()
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = mesh,
            InstanceCount = instanceCount,
        };
        return multiMesh;
    }

    private static MultiMeshInstance3D CreateMultiMeshInstance(
        string name,
        MultiMesh multiMesh,
        Material material
    )
    {
        return new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = multiMesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = ComponentHighlightCullMargin,
        };
    }

    private static ShaderMaterial CreateComponentHighlightMaterial(
        Shader shader,
        bool preserveYAxis
    )
    {
        ShaderMaterial material = new() { Shader = shader };
        material.SetShaderParameter("preserve_y_axis", preserveYAxis);
        return material;
    }

    private static Transform3D CreateEdgeTransform(Vector3 first, Vector3 second)
    {
        Vector3 offset = second - first;
        float length = offset.Length();
        if (Mathf.IsZeroApprox(length))
        {
            Basis degenerateBasis = new(Vector3.Right, Vector3.Zero, Vector3.Back);
            return new Transform3D(degenerateBasis, first);
        }

        Vector3 yAxis = offset / length;
        Vector3 helper = Mathf.Abs(yAxis.Dot(Vector3.Up)) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 xAxis = yAxis.Cross(helper).Normalized();
        Vector3 zAxis = xAxis.Cross(yAxis).Normalized();
        Basis basis = new(xAxis, yAxis * length, zAxis);
        return new Transform3D(basis, (first + second) * 0.5f);
    }

    public void ClearComponentHighlights()
    {
        ClearVertexAndFaceHighlights();
        if (_isEdgeActive is not null)
        {
            foreach (MeshEdgeVisuals visuals in _meshEdges.Values)
            {
                foreach (ulong edgeId in visuals.ActiveEdges)
                {
                    SetEdgeHighlightVisual(
                        visuals.Instance.Multimesh,
                        visuals.Indices[edgeId],
                        false
                    );
                }
                visuals.ActiveEdges.Clear();
            }
            _activeEdgeCount = 0;
            _isEdgeActive = null;
        }
    }

    private void ClearVertexAndFaceHighlights()
    {
        ShowFaceHover(null);
        _componentHighlightEntries.Clear();
        _vertexHighlightMultiMesh = null;
        _activeVertexCount = 0;
        if (_componentHighlights is null)
        {
            return;
        }

        _componentHighlights.Visible = false;
        _visualRoot.RemoveChild(_componentHighlights);
        _componentHighlights.QueueFree();
        _componentHighlights = null;
    }

    private void ReplaceMeshGhost(Node3D ghost, Transform3D transform)
    {
        ClearMeshGhost();
        ghost.Name = "MeshGhost";
        ghost.Transform = transform;
        _visualRoot.AddChild(ghost);
        _meshGhost = ghost;
    }

    private MeshInstance3D CreateWireInstance(ArrayMesh? mesh)
    {
        return new MeshInstance3D
        {
            Name = "Wire",
            Mesh = mesh,
            MaterialOverride = _ghostWireMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    private static ArrayMesh? BuildWireMesh(HalfEdgeMesh source)
    {
        return CreatePositionMesh(Mesh.PrimitiveType.Lines, CollectWireVertices(source).ToArray());
    }

    private static ArrayMesh? BuildPlanarWireMesh(HalfEdgeMesh source)
    {
        List<Vector3> vertices = CollectWireVertices(source);
        for (int index = 0; index < vertices.Count; index++)
        {
            Vector3 position = vertices[index];
            position.Y = 0f;
            vertices[index] = position;
        }
        return CreatePositionMesh(Mesh.PrimitiveType.Lines, vertices.ToArray());
    }

    private static List<Vector3> CollectWireVertices(HalfEdgeMesh source)
    {
        List<Vector3> wireVertices = [];
        foreach (MeshEdge edge in source.Edges())
        {
            (VertexID first, VertexID second) = source.GetVertices(edge);
            wireVertices.Add(source.GetVertexPosition(first));
            wireVertices.Add(source.GetVertexPosition(second));
        }
        return wireVertices;
    }

    private static ArrayMesh? CreatePositionMesh(Mesh.PrimitiveType primitive, Vector3[] vertices)
    {
        if (vertices.Length == 0)
        {
            return null;
        }

        Godot.Collections.Array arrays = [];
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;

        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(primitive, arrays);
        return mesh;
    }

    public void Dispose()
    {
        ClearComponentHighlights();
        _faceGeometry.Clear();
        foreach (Guid meshId in _meshEdges.Keys)
        {
            RemoveMeshEdges(meshId);
        }
        ClearMeshGhost();
        _transformGizmos.Dispose();
        _viewportLayers.Dispose();
    }
}
