using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class DocumentRenderer : IDisposable
{
    private const string DefaultSurfaceShaderPath = "res://src/services/DefaultSurface.gdshader";

    private readonly Node3D _renderRoot;
    private readonly MaterialTable _materials;
    private readonly TextureCatalog _textureCatalog;
    private readonly ShaderMaterial _defaultSurfaceMaterial;
    private readonly Dictionary<string, ShaderMaterial> _texturedMaterials = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<Guid, MeshInstance3D> _renderedMeshes = [];
    private bool _disposed;

    public IEnumerable<Guid> RenderedMeshIds => _renderedMeshes.Keys;

    public DocumentRenderer(
        Node3D renderRoot,
        MaterialTable materials,
        TextureCatalog textureCatalog
    )
    {
        _renderRoot = renderRoot;
        _materials = materials;
        _textureCatalog = textureCatalog;
        _defaultSurfaceMaterial = new() { Shader = GD.Load<Shader>(DefaultSurfaceShaderPath) };
        _defaultSurfaceMaterial.SetShaderParameter("base_color", new Color("#B8B8B8"));
        _textureCatalog.Rescanned += RefreshTextures;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _textureCatalog.Rescanned -= RefreshTextures;
        ClearRenderRoot();
        _texturedMaterials.Clear();
    }

    public void AddMesh(
        Guid id,
        Transform3D transform,
        HalfEdgeMesh mesh,
        TriangulatedMesh triangulated
    )
    {
        AddMesh(id, transform, BuildRenderMesh(mesh, triangulated));
    }

    public void ShowMeshCopyPreview(Guid id, Guid sourceId, Transform3D transform)
    {
        if (_renderedMeshes.TryGetValue(id, out MeshInstance3D? instance))
        {
            instance.Transform = transform;
        }
        else
        {
            AddMesh(id, transform, _renderedMeshes[sourceId].Mesh);
        }
    }

    private void AddMesh(Guid id, Transform3D transform, Mesh? mesh)
    {
        MeshInstance3D instance = new()
        {
            Name = $"Mesh_{id:N}",
            Mesh = mesh,
            Transform = transform,
        };
        _renderRoot.AddChild(instance);
        _renderedMeshes.Add(id, instance);
    }

    public void RemoveMesh(Guid id)
    {
        MeshInstance3D instance = _renderedMeshes[id];
        _renderRoot.RemoveChild(instance);
        instance.QueueFree();
        _renderedMeshes.Remove(id);
    }

    public void UpdateMesh(Guid id, HalfEdgeMesh mesh, TriangulatedMesh triangulated)
    {
        _renderedMeshes[id].Mesh = BuildRenderMesh(mesh, triangulated);
    }

    public void UpdateTransform(Guid id, Transform3D transform)
    {
        _renderedMeshes[id].Transform = transform;
    }

    private ArrayMesh? BuildRenderMesh(HalfEdgeMesh mesh, TriangulatedMesh triangulated)
    {
        if (triangulated.TriangleFaceIds.Length == 0)
        {
            return null;
        }

        // Triangles for a face are consecutive, and each face owns its corner vertices.
        uint firstMaterialId = mesh.GetFaceMaterialId(new FaceID(triangulated.TriangleFaceIds[0]));
        Dictionary<uint, List<int>> indicesByMaterial = [];
        ulong previousFaceId = triangulated.TriangleFaceIds[0];
        uint materialId = firstMaterialId;
        for (int triangle = 0; triangle < triangulated.TriangleFaceIds.Length; triangle++)
        {
            ulong faceId = triangulated.TriangleFaceIds[triangle];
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
                indicesByMaterial.Add(firstMaterialId, [.. triangulated.Indices.AsSpan(0, start)]);
            }

            if (!indicesByMaterial.TryGetValue(materialId, out List<int>? indices))
            {
                indices = [];
                indicesByMaterial.Add(materialId, indices);
            }
            indices.AddRange(triangulated.Indices.AsSpan(start, 3));
        }

        if (indicesByMaterial.Count == 0)
        {
            ArrayMesh singleSurface = triangulated.ToArrayMesh()!;
            singleSurface.SurfaceSetMaterial(0, GetSurfaceMaterial(firstMaterialId));
            return singleSurface;
        }

        ArrayMesh renderMesh = new();
        // Corner indices belong to just one surface. Zero denotes a corner not yet copied.
        int[] remappedIndices = new int[triangulated.Vertices.Length];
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
                    vertices.Add(triangulated.Vertices[sourceIndex]);
                    normals.Add(triangulated.Normals[sourceIndex]);
                    uvs.Add(triangulated.UVs[sourceIndex]);
                    remappedIndices[sourceIndex] = vertices.Count;
                }
                indices[i] = remappedIndices[sourceIndex] - 1;
            }

            int surface = renderMesh.GetSurfaceCount();
            TriangulatedMesh.AddSurface(renderMesh, [.. vertices], [.. normals], [.. uvs], indices);
            renderMesh.SurfaceSetMaterial(surface, GetSurfaceMaterial(surfaceMaterialId));
        }
        return renderMesh;
    }

    private ShaderMaterial GetSurfaceMaterial(uint id)
    {
        if (_materials.GetKey(id) is not { } key)
        {
            return _defaultSurfaceMaterial;
        }

        if (!_texturedMaterials.TryGetValue(key, out ShaderMaterial? material))
        {
            material = new ShaderMaterial { Shader = _defaultSurfaceMaterial.Shader };
            material.SetShaderParameter("base_color", Colors.White);
            UpdateTexture(key, material);
            _texturedMaterials.Add(key, material);
        }
        return material;
    }

    private void RefreshTextures()
    {
        // Updating shared materials also refreshes any geometry or copy previews using them.
        foreach ((string key, ShaderMaterial material) in _texturedMaterials)
        {
            UpdateTexture(key, material);
        }
    }

    private void UpdateTexture(string key, ShaderMaterial material)
    {
        ImageTexture? texture = null;
        if (_textureCatalog.Entries.TryGetValue(key, out TextureCatalogEntry? entry))
        {
            using Image image = new();
            if (image.Load(entry.BaseColorPath) == Error.Ok && !image.IsEmpty())
            {
                image.GenerateMipmaps();
                texture = ImageTexture.CreateFromImage(image);
            }
        }

        material.SetShaderParameter(
            "base_color_texture",
            texture is null ? default(Variant) : texture
        );
        material.SetShaderParameter("missing_texture", texture is null);
    }

    private void ClearRenderRoot()
    {
        foreach (MeshInstance3D instance in _renderedMeshes.Values)
        {
            _renderRoot.RemoveChild(instance);
            instance.Free();
        }
        _renderedMeshes.Clear();
    }
}
