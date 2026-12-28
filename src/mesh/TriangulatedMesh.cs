using Godot;

namespace TREditor.Mesh;

// TODO: We really need to investigate getting rid of this class for performance reasons.
// Why have an intermediate copy into this class just so it can then be copied again into a MeshInstance3D
// for Godot rendering?
internal sealed class TriangulatedMesh
{
    internal TriangulatedMesh(
        Vector3[] vertices,
        Vector3[] normals,
        Vector2[] uvs,
        int[] indices,
        ulong[] triangleFaceIds
    )
    {
        Vertices = vertices;
        Normals = normals;
        UVs = uvs;
        Indices = indices;
        TriangleFaceIds = triangleFaceIds;
    }

    public Vector3[] Vertices { get; }
    public Vector3[] Normals { get; }
    public Vector2[] UVs { get; }
    public int[] Indices { get; }
    public ulong[] TriangleFaceIds { get; }

    // Returns null when there are no triangles, since Godot rejects empty surfaces.
    public ArrayMesh? ToArrayMesh()
    {
        if (Indices.Length == 0)
        {
            return null;
        }

        ArrayMesh mesh = new();
        AddSurface(mesh, Vertices, Normals, UVs, Indices);
        return mesh;
    }

    internal static void AddSurface(
        ArrayMesh mesh,
        Vector3[] vertices,
        Vector3[] normals,
        Vector2[] uvs,
        int[] indices
    )
    {
        using Godot.Collections.Array arrays = [];
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
    }
}
