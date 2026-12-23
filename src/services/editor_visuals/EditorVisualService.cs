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

internal readonly record struct EdgeHighlightVisual(
    Guid MeshId,
    ulong ComponentId,
    Vector3 First,
    Vector3 Second,
    bool Active
);

class EditorVisualService : IDisposable
{
    private enum ComponentHighlightShape
    {
        Vertex,
        Edge,
    }

    private readonly record struct ComponentHighlightKey(Guid MeshId, ulong ComponentId);

    private readonly record struct ComponentHighlightEntry(int Index, bool Active);

    private const string ComponentHighlightShaderPath =
        "res://src/services/editor_visuals/ComponentHighlight.gdshader";
    private const float ComponentHighlightCullMargin = 1_000f;

    private static readonly Color MutedComponentColor = new(0.20f, 0.55f, 1.00f, 0.75f);
    private static readonly Color ActiveComponentColor = new(1f, 0.65f, 0.05f, 0.9f);

    private readonly Node3D _visualRoot;
    private readonly ViewportVisualLayers _viewportLayers;
    private readonly TransformGizmoVisuals _transformGizmos;
    private Node3D? _meshGhost;
    private Node3D? _componentHighlights;
    private MultiMesh? _componentHighlightMultiMesh;
    private ComponentHighlightShape _componentHighlightShape;
    private readonly Dictionary<
        ComponentHighlightKey,
        ComponentHighlightEntry
    > _componentHighlightEntries = [];

    internal int ActiveComponentHighlightCount { get; private set; }

    public event Action<Transform3D>? TransformGizmoBegin
    {
        add => _transformGizmos.TransformBegin += value;
        remove => _transformGizmos.TransformBegin -= value;
    }

    public event Action<Transform3D>? TransformGizmoChanged
    {
        add => _transformGizmos.TransformChanged += value;
        remove => _transformGizmos.TransformChanged -= value;
    }

    public event Action? TransformGizmoEnd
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

    private readonly StandardMaterial3D _faceHighlightMaterial = new()
    {
        AlbedoColor = new Color(1.0f, 0.65f, 0.05f, 0.4f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        DisableFog = true,
    };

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
        _vertexHighlightMaterial = CreateComponentHighlightMaterial(
            shader,
            preserveYAxis: false
        );
        _edgeHighlightMaterial = CreateComponentHighlightMaterial(
            shader,
            preserveYAxis: true
        );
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

    public void ShowFaceHighlights(IEnumerable<FaceHighlightVisual> highlights)
    {
        ClearComponentHighlights();
        Node3D? root = null;
        int index = 0;
        foreach (FaceHighlightVisual highlight in highlights)
        {
            root ??= new Node3D { Name = "FaceHighlights" };
            // TODO: Retriangulation could be expensive on something like a "Select All" faces
            // on a complex mesh.
            root.AddChild(
                new MeshInstance3D
                {
                    Name = $"FaceHighlight{index++}",
                    Mesh = highlight.Mesh.Triangulate(highlight.Face).ToArrayMesh(),
                    MaterialOverride = _faceHighlightMaterial,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Transform = highlight.Transform,
                }
            );
        }

        if (root is null)
        {
            return;
        }

        _visualRoot.AddChild(root);
        _componentHighlights = root;
    }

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

    public void ShowMeshEdges(
        Document document,
        Func<Guid, ulong, bool>? isActive = null,
        IReadOnlyDictionary<Guid, HalfEdgeMesh>? displayedMeshes = null
    )
    {
        List<EdgeHighlightVisual> highlights = [];
        foreach ((Guid meshId, DocumentMesh documentMesh) in document.GetMeshes())
        {
            HalfEdgeMesh mesh = displayedMeshes?.GetValueOrDefault(meshId) ?? documentMesh.Mesh;
            foreach (MeshEdge edge in mesh.Edges())
            {
                (VertexID first, VertexID second) = mesh.GetVertices(edge);
                highlights.Add(
                    new EdgeHighlightVisual(
                        meshId,
                        edge.Id,
                        documentMesh.Transform * mesh.GetVertexPosition(first),
                        documentMesh.Transform * mesh.GetVertexPosition(second),
                        isActive?.Invoke(meshId, edge.Id) == true
                    )
                );
            }
        }
        ShowEdgeHighlights(highlights);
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
        _componentHighlightMultiMesh = multiMesh;
        _componentHighlightShape = ComponentHighlightShape.Vertex;

        for (int index = 0; index < visuals.Count; index++)
        {
            VertexHighlightVisual visual = visuals[index];
            AddComponentHighlight(
                new ComponentHighlightKey(visual.MeshId, visual.ComponentId),
                index,
                CreateVertexTransform(visual.Position),
                visual.Active
            );
        }
    }

    public void ShowEdgeHighlights(IEnumerable<EdgeHighlightVisual> highlights)
    {
        ClearComponentHighlights();
        List<EdgeHighlightVisual> visuals = [.. highlights];
        if (visuals.Count == 0)
        {
            return;
        }

        MultiMesh multiMesh = CreateMultiMesh(_edgeHighlightMesh, visuals.Count);
        Node3D root = new() { Name = "EdgeHighlights" };
        root.AddChild(
            CreateMultiMeshInstance("EdgeHighlight", multiMesh, _edgeHighlightMaterial)
        );
        _visualRoot.AddChild(root);
        _componentHighlights = root;
        _componentHighlightMultiMesh = multiMesh;
        _componentHighlightShape = ComponentHighlightShape.Edge;

        for (int index = 0; index < visuals.Count; index++)
        {
            EdgeHighlightVisual visual = visuals[index];
            AddComponentHighlight(
                new ComponentHighlightKey(visual.MeshId, visual.ComponentId),
                index,
                CreateEdgeTransform(visual.First, visual.Second),
                visual.Active
            );
        }
    }

    public void SetComponentHighlightActive(Guid meshId, ulong componentId, bool active)
    {
        ComponentHighlightKey key = new(meshId, componentId);
        if (
            !_componentHighlightEntries.TryGetValue(key, out ComponentHighlightEntry entry)
            || entry.Active == active
        )
        {
            return;
        }

        SetComponentHighlightVisual(entry, active);
        _componentHighlightEntries[key] = entry with { Active = active };
        ActiveComponentHighlightCount += active ? 1 : -1;
    }

    private void AddComponentHighlight(
        ComponentHighlightKey key,
        int index,
        Transform3D transform,
        bool active
    )
    {
        ComponentHighlightEntry entry = new(index, active);
        _componentHighlightEntries.Add(key, entry);
        _componentHighlightMultiMesh!.SetInstanceTransform(index, transform);
        SetComponentHighlightVisual(entry, active);
        ActiveComponentHighlightCount += active ? 1 : 0;
    }

    private void SetComponentHighlightVisual(ComponentHighlightEntry entry, bool active)
    {
        _componentHighlightMultiMesh!.SetInstanceCustomData(
            entry.Index,
            new Color(GetComponentHighlightRadiusPixels(active), 0f, 0f, 0f)
        );
        _componentHighlightMultiMesh.SetInstanceColor(
            entry.Index,
            active ? ActiveComponentColor : MutedComponentColor
        );
    }

    private float GetComponentHighlightRadiusPixels(bool active)
    {
        return _componentHighlightShape == ComponentHighlightShape.Vertex
            ? active
                ? ComponentSelectionMetrics.ActiveVertexRadiusPixels
                : ComponentSelectionMetrics.MutedVertexRadiusPixels
            : active
                ? ComponentSelectionMetrics.ActiveEdgeRadiusPixels
                : ComponentSelectionMetrics.MutedEdgeRadiusPixels;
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
            Basis degenerateBasis = new(
                Vector3.Right,
                Vector3.Zero,
                Vector3.Back
            );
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
        _componentHighlightEntries.Clear();
        _componentHighlightMultiMesh = null;
        ActiveComponentHighlightCount = 0;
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
        return CreateLineMesh(CollectWireVertices(source));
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
        return CreateLineMesh(vertices);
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

    private static ArrayMesh? CreateLineMesh(List<Vector3> vertices)
    {
        if (vertices.Count == 0)
        {
            return null;
        }

        Godot.Collections.Array wireArrays = [];
        wireArrays.Resize((int)Mesh.ArrayType.Max);
        wireArrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();

        ArrayMesh wireMesh = new();
        wireMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, wireArrays);
        return wireMesh;
    }

    public void Dispose()
    {
        ClearComponentHighlights();
        ClearMeshGhost();
        _transformGizmos.Dispose();
        _viewportLayers.Dispose();
    }
}
