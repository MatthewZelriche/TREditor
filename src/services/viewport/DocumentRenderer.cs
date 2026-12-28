using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class DocumentRenderer : IDisposable
{
    private const string DefaultSurfaceShaderPath =
        "res://src/services/viewport/DefaultSurface.gdshader";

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
        AddMesh(id, transform, triangulated.ToArrayMesh(mesh, GetSurfaceMaterial));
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
        _renderedMeshes[id].Mesh = triangulated.ToArrayMesh(mesh, GetSurfaceMaterial);
    }

    public void UpdateTransform(Guid id, Transform3D transform)
    {
        _renderedMeshes[id].Transform = transform;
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
        using Image image = new();
        ImageTexture? texture = _textureCatalog.TryLoadBaseColor(key, image)
            ? ImageTexture.CreateFromImage(image)
            : null;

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
