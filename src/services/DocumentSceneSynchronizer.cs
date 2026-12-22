using System;
using Godot;
using TREditor.Mesh;

// Projects the authoritative document into render and picking representations.
// It is the sole document-change subscriber and triangulates each geometry update once.
// Owns services that need automatic synchronization with document state
sealed class DocumentSceneSynchronizer : IDisposable
{
    private readonly Document _document;
    private readonly DocumentRenderer _renderer;
    private readonly PickingService _picking;
    private bool _disposed;

    public PickingService Picking => _picking;

    public void ShowGeometryPreview(Guid id, HalfEdgeMesh mesh) =>
        _renderer.UpdateGeometry(id, mesh.Triangulate());

    public void ClearGeometryPreview(Guid id)
    {
        if (_document.FindMesh(id) is { } mesh)
        {
            _renderer.UpdateGeometry(id, mesh.Triangulate());
        }
    }

    public DocumentSceneSynchronizer(Node3D worldRoot, Document document)
    {
        ArgumentNullException.ThrowIfNull(worldRoot);
        ArgumentNullException.ThrowIfNull(document);

        _document = document;
        _renderer = new DocumentRenderer(worldRoot);
        _picking = new PickingService(worldRoot);
        _document.MeshChanged += OnMeshChanged;
        BuildDocument();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _document.MeshChanged -= OnMeshChanged;
        _renderer.Dispose();
        _picking.Dispose();
    }

    private void BuildDocument()
    {
        foreach ((Guid id, DocumentMesh mesh) in _document.GetMeshes())
        {
            AddMesh(id, mesh);
        }
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        switch (change.Kind)
        {
            case DocumentMeshChangeKind.Added:
                AddMesh(change.MeshId, _document.GetDocumentMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Removed:
                _renderer.RemoveMesh(change.MeshId);
                _picking.RemoveMesh(change.MeshId);
                break;
            case DocumentMeshChangeKind.Geometry:
                UpdateGeometry(change.MeshId, _document.GetMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Transform:
                Transform3D transform = _document.GetMeshTransform(change.MeshId);
                _renderer.UpdateTransform(change.MeshId, transform);
                _picking.UpdateTransform(change.MeshId, transform);
                break;
        }
    }

    private void AddMesh(Guid id, DocumentMesh mesh)
    {
        TriangulatedMesh triangulated = mesh.Mesh.Triangulate();
        _renderer.AddMesh(id, mesh.Transform, triangulated);
        _picking.AddMesh(id, mesh.Transform, mesh.Mesh, triangulated);
    }

    private void UpdateGeometry(Guid id, HalfEdgeMesh mesh)
    {
        TriangulatedMesh triangulated = mesh.Triangulate();
        _renderer.UpdateGeometry(id, triangulated);
        _picking.UpdateGeometry(id, mesh, triangulated);
    }
}
