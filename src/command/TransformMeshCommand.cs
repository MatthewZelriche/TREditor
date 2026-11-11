using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Godot;

internal readonly record struct MeshTransformChange(
    Guid MeshId,
    Transform3D Before,
    Transform3D After
);

internal sealed class TransformMeshCommand : Command
{
    private readonly Document _document;
    private readonly ImmutableArray<MeshTransformChange> _changes;

    public override string Name => _changes.Length == 1 ? "Transform Mesh" : "Transform Meshes";

    public TransformMeshCommand(
        Document document,
        IEnumerable<MeshTransformChange> changes
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(changes);
        _document = document;
        _changes = [.. changes];
        ArgumentOutOfRangeException.ThrowIfZero(_changes.Length, nameof(changes));
    }

    public override void Execute()
    {
        Apply(after: true);
    }

    public override void Undo()
    {
        Apply(after: false);
    }

    private void Apply(bool after)
    {
        foreach (MeshTransformChange change in _changes)
        {
            _document.SetMeshTransform(change.MeshId, after ? change.After : change.Before);
        }
    }
}
