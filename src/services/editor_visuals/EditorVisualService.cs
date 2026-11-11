using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class EditorVisualService : IDisposable
{
    private readonly Node3D _visualRoot;
    private readonly ViewportVisualLayers _viewportLayers;
    private readonly TransformGizmoVisuals _transformGizmos;
    private Node3D? _meshGhost;
    private MeshInstance3D? _faceHighlight;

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

    public EditorVisualService(Node3D visualRoot, MainViewportArea viewportArea)
    {
        _visualRoot = visualRoot;
        _viewportLayers = new ViewportVisualLayers(viewportArea);
        _transformGizmos = new TransformGizmoVisuals(_viewportLayers);
    }

    public void ShowTransformGizmos(Vector3 position)
    {
        _transformGizmos.Show(position);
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

    public void HighlightFace(HalfEdgeMesh source, FaceID face, Transform3D transform)
    {
        ClearFaceHighlight();
        // TODO: Retriangulation could be expensive on something like a "Select All" faces on a
        // complex mesh.
        _faceHighlight = new MeshInstance3D
        {
            Name = "FaceHighlight",
            Mesh = source.Triangulate(face).ToArrayMesh(),
            MaterialOverride = _faceHighlightMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = transform,
        };
        _visualRoot.AddChild(_faceHighlight);
    }

    public void ClearFaceHighlight()
    {
        if (_faceHighlight is null)
        {
            return;
        }

        _faceHighlight.Visible = false;
        _visualRoot.RemoveChild(_faceHighlight);
        _faceHighlight.QueueFree();
        _faceHighlight = null;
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
        ClearFaceHighlight();
        ClearMeshGhost();
        _transformGizmos.Dispose();
        _viewportLayers.Dispose();
    }
}
