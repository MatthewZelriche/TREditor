using System;
using System.Diagnostics;
using System.Linq;
using TREditor.Mesh;

internal sealed class DeleteSelectionCommand : Command
{
    private readonly Document _document;
    private readonly SelectionState _selection;
    private readonly SelectionState.Snapshot _before;
    private readonly DocumentMesh[] _removedMeshes;
    private readonly MeshPatch?[] _patches;

    public override string Name =>
        _before.Mode switch
        {
            SelectionMode.Object => "Delete Objects",
            SelectionMode.Vertex => "Delete Vertices",
            SelectionMode.Edge => "Delete Edges",
            SelectionMode.Face => "Delete Faces",
            _ => throw new UnreachableException(),
        };

    public DeleteSelectionCommand(Document document, SelectionState selection)
    {
        Debug.Assert(!selection.IsEmpty);
        _document = document;
        _selection = selection;
        _before = selection.Capture();
        _removedMeshes =
            _before.Mode == SelectionMode.Object
                ?
                [
                    .. _before.MeshSelections.Select(group =>
                        document.GetDocumentMesh(group.MeshId)
                    ),
                ]
                : [];
        _patches =
            _before.Mode == SelectionMode.Object
                ? []
                : new MeshPatch?[_before.MeshSelections.Length];
    }

    public override void Execute()
    {
        SelectionState.Snapshot after = SelectionState.Snapshot.Empty(_before.Mode);
        if (_before.Mode == SelectionMode.Object)
        {
            _selection.Apply(after);
            foreach (MeshSelectionGroup group in _before.MeshSelections)
            {
                bool removed = _document.RemoveMesh(group.MeshId);
                Debug.Assert(removed);
            }
            return;
        }

        for (int index = 0; index < _patches.Length; index++)
        {
            MeshSelectionGroup group = _before.MeshSelections[index];
            HalfEdgeMesh mesh = _document.GetMesh(group.MeshId);
            _patches[index] = _before.Mode switch
            {
                SelectionMode.Vertex => mesh.DeleteVertices(
                    group.ComponentIds.Select(id => new VertexID(id)).ToArray()
                ),
                SelectionMode.Edge => mesh.DeleteEdges(
                    group.ComponentIds.Select(id => new HalfEdgeID(id))
                ),
                SelectionMode.Face => mesh.DeleteFaces(
                    group.ComponentIds.Select(id => new FaceID(id))
                ),
                _ => throw new UnreachableException(),
            };
        }
        _selection.Apply(after);
        NotifyGeometryChanged();
    }

    public override void Undo()
    {
        if (_before.Mode == SelectionMode.Object)
        {
            for (int index = 0; index < _removedMeshes.Length; index++)
            {
                DocumentMesh mesh = _removedMeshes[index];
                _document.AddMesh(_before.MeshSelections[index].MeshId, mesh.Mesh, mesh.Transform);
            }
            _selection.Apply(_before);
            return;
        }

        for (int index = _patches.Length - 1; index >= 0; index--)
        {
            MeshPatch? patch = _patches[index];
            Debug.Assert(patch is not null);
            _document.GetMesh(_before.MeshSelections[index].MeshId).Revert(patch);
            _patches[index] = null;
        }
        _selection.Apply(_before);
        NotifyGeometryChanged();
    }

    private void NotifyGeometryChanged()
    {
        foreach (MeshSelectionGroup group in _before.MeshSelections)
        {
            _document.MarkMeshGeometryDirty(group.MeshId);
        }
    }
}
