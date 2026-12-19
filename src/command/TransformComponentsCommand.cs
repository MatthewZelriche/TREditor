using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using TREditor.Mesh;

internal readonly record struct ComponentVertexChange(
    Guid MeshId,
    VertexID Vertex,
    Vector3 After
);

internal sealed class TransformComponentsCommand : Command
{
    private readonly Document _document;
    private readonly ImmutableArray<ComponentVertexChange> _changes;
    private readonly Dictionary<Guid, MeshPatch> _patches = [];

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
        foreach (var group in _changes.GroupBy(change => change.MeshId))
        {
            HalfEdgeMesh mesh = _document.GetMesh(group.Key);
            using MeshRecording recording = mesh.BeginRecording();
            foreach (ComponentVertexChange change in group)
            {
                mesh.SetVertexPosition(change.Vertex, change.After);
            }
            _patches.Add(group.Key, recording.Commit());
        }

        foreach (Guid meshId in _patches.Keys)
        {
            _document.MarkMeshGeometryDirty(meshId);
        }
    }

    public override void Undo()
    {
        foreach ((Guid meshId, MeshPatch patch) in _patches)
        {
            _document.GetMesh(meshId).Revert(patch);
        }
        foreach (Guid meshId in _patches.Keys)
        {
            _document.MarkMeshGeometryDirty(meshId);
        }
        _patches.Clear();
    }
}
