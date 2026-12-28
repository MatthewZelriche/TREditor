using System;
using System.Collections.Generic;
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

    internal ArrayMesh? ToArrayMesh(HalfEdgeMesh mesh, Func<uint, Material> getMaterial)
    {
        if (TriangleFaceIds.Length == 0)
        {
            return null;
        }

        // Triangles for a face are consecutive, and each face owns its corner vertices.
        uint firstMaterialId = mesh.GetFaceMaterialId(new FaceID(TriangleFaceIds[0]));
        Dictionary<uint, List<int>> indicesByMaterial = [];
        ulong previousFaceId = TriangleFaceIds[0];
        uint materialId = firstMaterialId;
        for (int triangle = 0; triangle < TriangleFaceIds.Length; triangle++)
        {
            ulong faceId = TriangleFaceIds[triangle];
            if (faceId != previousFaceId)
            {
                previousFaceId = faceId;
                materialId = mesh.GetFaceMaterialId(new FaceID(faceId));
            }

            int start = triangle * 3;
            if (indicesByMaterial.Count == 0)
            {
                if (materialId == firstMaterialId)
                {
                    continue;
                }
                indicesByMaterial.Add(firstMaterialId, [.. Indices.AsSpan(0, start)]);
            }

            if (!indicesByMaterial.TryGetValue(materialId, out List<int>? indices))
            {
                indices = [];
                indicesByMaterial.Add(materialId, indices);
            }
            indices.AddRange(Indices.AsSpan(start, 3));
        }

        if (indicesByMaterial.Count == 0)
        {
            ArrayMesh singleSurface = ToArrayMesh()!;
            singleSurface.SurfaceSetMaterial(0, getMaterial(firstMaterialId));
            return singleSurface;
        }

        ArrayMesh renderMesh = new();
        // Corner indices belong to just one surface. Zero denotes a corner not yet copied.
        int[] remappedIndices = new int[Vertices.Length];
        foreach ((uint surfaceMaterialId, List<int> sourceIndices) in indicesByMaterial)
        {
            List<Vector3> vertices = [];
            List<Vector3> normals = [];
            List<Vector2> uvs = [];
            int[] indices = new int[sourceIndices.Count];
            for (int i = 0; i < indices.Length; i++)
            {
                int sourceIndex = sourceIndices[i];
                if (remappedIndices[sourceIndex] == 0)
                {
                    vertices.Add(Vertices[sourceIndex]);
                    normals.Add(Normals[sourceIndex]);
                    uvs.Add(UVs[sourceIndex]);
                    remappedIndices[sourceIndex] = vertices.Count;
                }
                indices[i] = remappedIndices[sourceIndex] - 1;
            }

            int surface = renderMesh.GetSurfaceCount();
            AddSurface(renderMesh, [.. vertices], [.. normals], [.. uvs], indices);
            renderMesh.SurfaceSetMaterial(surface, getMaterial(surfaceMaterialId));
        }
        return renderMesh;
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
