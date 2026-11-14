using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Godot;
using TREditor.Mesh;

internal readonly record struct ComponentVertexChange(
    Guid MeshId,
    VertexID Vertex,
    Vector3 Before,
    Vector3 After
);

internal sealed class TransformComponentsCommand : Command
{
    private readonly Document _document;
    private readonly ImmutableArray<ComponentVertexChange> _changes;

    public override string Name => "Translate Components";

    public TransformComponentsCommand(
        Document document,
        IEnumerable<ComponentVertexChange> changes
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
        HashSet<Guid> changedMeshes = [];
        foreach (ComponentVertexChange change in _changes)
        {
            _document
                .GetMesh(change.MeshId)
                .SetVertexPosition(change.Vertex, after ? change.After : change.Before);
            changedMeshes.Add(change.MeshId);
        }

        foreach (Guid meshId in changedMeshes)
        {
            _document.MarkMeshGeometryDirty(meshId);
        }
    }
}
