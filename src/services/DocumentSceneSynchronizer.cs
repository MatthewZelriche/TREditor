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
    private readonly EditorVisualService? _editorVisuals;
    private bool _disposed;

    public PickingService Picking => _picking;

    public void ShowMeshCopyPreview(Guid id, Guid sourceId, Transform3D transform)
    {
        _renderer.ShowMeshCopyPreview(id, sourceId, transform);
        _editorVisuals?.UpdateMeshEdges(id, _document.GetMesh(sourceId), transform);
    }

    public void ClearMeshCopyPreview(Guid id)
    {
        _renderer.RemoveMesh(id);
        _editorVisuals?.RemoveMeshEdges(id);
    }

    public void ShowGeometryPreview(Guid id, HalfEdgeMesh mesh)
    {
        TriangulatedMesh triangulated = mesh.Triangulate();
        _renderer.UpdateGeometry(id, triangulated);
        _editorVisuals?.UpdateFaceHighlightGeometry(id, triangulated);
        _editorVisuals?.UpdateMeshEdges(id, mesh, _document.GetMeshTransform(id));
    }

    public void ClearGeometryPreview(Guid id)
    {
        if (_document.FindMesh(id) is { } mesh)
        {
            UpdateGeometry(id, mesh);
        }
    }

    public DocumentSceneSynchronizer(
        Node3D worldRoot,
        Document document,
        EditorVisualService? editorVisuals = null
    )
    {
        ArgumentNullException.ThrowIfNull(worldRoot);
        ArgumentNullException.ThrowIfNull(document);

        _document = document;
        _editorVisuals = editorVisuals;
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
        foreach (Guid id in _renderer.RenderedMeshIds)
        {
            _editorVisuals?.RemoveFaceHighlightGeometry(id);
            _editorVisuals?.RemoveMeshEdges(id);
        }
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
                _editorVisuals?.RemoveFaceHighlightGeometry(change.MeshId);
                _editorVisuals?.RemoveMeshEdges(change.MeshId);
                break;
            case DocumentMeshChangeKind.Geometry:
                UpdateGeometry(change.MeshId, _document.GetMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Transform:
                Transform3D transform = _document.GetMeshTransform(change.MeshId);
                _renderer.UpdateTransform(change.MeshId, transform);
                _picking.UpdateTransform(change.MeshId, transform);
                _editorVisuals?.UpdateMeshEdges(
                    change.MeshId,
                    _document.GetMesh(change.MeshId),
                    transform
                );
                break;
        }
    }

    private void AddMesh(Guid id, DocumentMesh mesh)
    {
        TriangulatedMesh triangulated = mesh.Mesh.Triangulate();
        _renderer.AddMesh(id, mesh.Transform, triangulated);
        _picking.AddMesh(id, mesh.Transform, mesh.Mesh, triangulated);
        _editorVisuals?.UpdateFaceHighlightGeometry(id, triangulated);
        _editorVisuals?.UpdateMeshEdges(id, mesh.Mesh, mesh.Transform);
    }

    private void UpdateGeometry(Guid id, HalfEdgeMesh mesh)
    {
        TriangulatedMesh triangulated = mesh.Triangulate();
        _renderer.UpdateGeometry(id, triangulated);
        _picking.UpdateGeometry(id, mesh, triangulated);
        _editorVisuals?.UpdateFaceHighlightGeometry(id, triangulated);
        _editorVisuals?.UpdateMeshEdges(id, mesh, _document.GetMeshTransform(id));
    }
}
