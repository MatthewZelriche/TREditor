using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class DocumentRenderer : IDisposable
{
    private const string DefaultSurfaceShaderPath = "res://src/services/DefaultSurface.gdshader";

    private readonly Node3D _renderRoot;
    private readonly ShaderMaterial _defaultSurfaceMaterial;
    private readonly Dictionary<Guid, MeshInstance3D> _renderedMeshes = [];
    private bool _disposed;

    public IEnumerable<Guid> RenderedMeshIds => _renderedMeshes.Keys;

    public DocumentRenderer(Node3D renderRoot)
    {
        _renderRoot = renderRoot;
        _defaultSurfaceMaterial = new() { Shader = GD.Load<Shader>(DefaultSurfaceShaderPath) };
        _defaultSurfaceMaterial.SetShaderParameter("base_color", new Color("#B8B8B8"));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearRenderRoot();
    }

    public void AddMesh(Guid id, Transform3D transform, TriangulatedMesh triangulated)
    {
        AddMesh(id, transform, triangulated.ToArrayMesh());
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
            MaterialOverride = _defaultSurfaceMaterial,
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

    public void UpdateGeometry(Guid id, TriangulatedMesh triangulated)
    {
        _renderedMeshes[id].Mesh = triangulated.ToArrayMesh();
    }

    public void UpdateTransform(Guid id, Transform3D transform)
    {
        _renderedMeshes[id].Transform = transform;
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
