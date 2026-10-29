using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class EditorVisualService
{
    private readonly StandardMaterial3D _ghostFillMaterial = new()
    {
        AlbedoColor = new Color(0.055f, 0.065f, 0.085f, 0.58f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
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

    public Node3D CreateMeshGhost(HalfEdgeMesh source)
    {
        MeshInstance3D fill = new()
        {
            Name = "Fill",
            Mesh = source.Triangulate().ToArrayMesh(),
            MaterialOverride = _ghostFillMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };

        MeshInstance3D wire = new()
        {
            Name = "Wire",
            Mesh = BuildWireMesh(source),
            MaterialOverride = _ghostWireMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };

        Node3D ghost = new() { Name = "MeshGhost" };
        ghost.AddChild(fill);
        ghost.AddChild(wire);
        return ghost;
    }

    private static ArrayMesh? BuildWireMesh(HalfEdgeMesh source)
    {
        List<Vector3> wireVertices = [];
        foreach (MeshEdge edge in source.Edges())
        {
            (VertexID first, VertexID second) = source.GetVertices(edge);
            wireVertices.Add(source.GetVertexPosition(first));
            wireVertices.Add(source.GetVertexPosition(second));
        }

        if (wireVertices.Count == 0)
        {
            return null;
        }

        Godot.Collections.Array wireArrays = [];
        wireArrays.Resize((int)Mesh.ArrayType.Max);
        wireArrays[(int)Mesh.ArrayType.Vertex] = wireVertices.ToArray();

        ArrayMesh wireMesh = new();
        wireMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, wireArrays);
        return wireMesh;
    }
}
