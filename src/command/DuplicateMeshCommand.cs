using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

internal readonly record struct MeshDuplication(Guid SourceId, Guid MeshId, Transform3D Transform);

internal sealed class DuplicateMeshCommand : Command
{
    private readonly Document _document;
    private readonly SelectionState _selection;
    private readonly SelectionState.Snapshot _before;
    private readonly SelectionState.Snapshot _after;
    private readonly List<(Guid Id, DocumentMesh Mesh)> _copies = [];

    public override string Name => _copies.Count == 1 ? "Duplicate Mesh" : "Duplicate Meshes";

    public DuplicateMeshCommand(
        Document document,
        SelectionState selection,
        IEnumerable<MeshDuplication> duplicates
    )
    {
        _document = document;
        _selection = selection;
        _before = selection.Capture();
        Debug.Assert(_before.Mode == SelectionMode.Object);

        List<MeshSelectionGroup> groups = [];
        foreach (MeshDuplication duplicate in duplicates)
        {
            DocumentMesh copy = new(
                document.GetMesh(duplicate.SourceId).Copy(),
                duplicate.Transform
            );
            _copies.Add((duplicate.MeshId, copy));
            groups.Add(new MeshSelectionGroup(duplicate.MeshId));
        }
        Debug.Assert(_copies.Count > 0);
        _after = new SelectionState.Snapshot(SelectionMode.Object, groups);
    }

    public override void Execute()
    {
        foreach ((Guid id, DocumentMesh copy) in _copies)
        {
            _document.AddMesh(id, copy.Mesh, copy.Transform);
        }
        _selection.Apply(_after);
    }

    public override void Undo()
    {
        _selection.Apply(_before);
        foreach ((Guid id, _) in _copies)
        {
            bool removed = _document.RemoveMesh(id);
            Debug.Assert(removed);
        }
    }
}
