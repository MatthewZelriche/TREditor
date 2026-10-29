using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class DocumentRenderer
{
    private readonly Node3D _renderRoot;
    private readonly Dictionary<Guid, MeshInstance3D> _renderedMeshes = [];
    private Document _document;

    public DocumentRenderer(Node3D renderRoot, Document document)
    {
        _renderRoot = renderRoot;
        _document = document;
        _document.MeshChanged += OnMeshChanged;
        RenderDocument();
    }

    public void SetDocument(Document document)
    {
        if (ReferenceEquals(_document, document))
        {
            return;
        }

        _document.MeshChanged -= OnMeshChanged;
        _document = document;
        _document.MeshChanged += OnMeshChanged;
        RenderDocument();
    }

    // Performs a full re-render of the entire document
    private void RenderDocument()
    {
        ClearRenderRoot();
        foreach ((Guid id, DocumentMesh mesh) in _document.GetMeshes())
        {
            AddRenderedMesh(id, mesh);
        }
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        switch (change.Kind)
        {
            case DocumentMeshChangeKind.Added:
                AddRenderedMesh(change.MeshId, _document.GetDocumentMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Removed:
                RemoveRenderedMesh(change.MeshId);
                break;
            case DocumentMeshChangeKind.Geometry:
                _renderedMeshes[change.MeshId].Mesh = BuildRenderMesh(
                    _document.GetMesh(change.MeshId)
                );
                break;
            case DocumentMeshChangeKind.Transform:
                _renderedMeshes[change.MeshId].Transform = _document.GetMeshTransform(
                    change.MeshId
                );
                break;
        }
    }

    private void AddRenderedMesh(Guid id, DocumentMesh mesh)
    {
        MeshInstance3D instance = new()
        {
            Name = $"Mesh_{id:N}",
            Mesh = BuildRenderMesh(mesh.Mesh),
            Transform = mesh.Transform,
        };
        _renderRoot.AddChild(instance);
        _renderedMeshes.Add(id, instance);
    }

    private void RemoveRenderedMesh(Guid id)
    {
        MeshInstance3D instance = _renderedMeshes[id];
        _renderRoot.RemoveChild(instance);
        instance.QueueFree();
        _renderedMeshes.Remove(id);
    }

    private void ClearRenderRoot()
    {
        foreach (MeshInstance3D instance in _renderedMeshes.Values)
        {
            _renderRoot.RemoveChild(instance);
            instance.QueueFree();
        }
        _renderedMeshes.Clear();
    }

    private static ArrayMesh? BuildRenderMesh(HalfEdgeMesh mesh)
    {
        return mesh.Triangulate().ToArrayMesh();
    }
}
