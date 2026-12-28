using System;
using System.Collections.Generic;
using System.Linq;
using TREditor.Mesh;

internal sealed class DissolveVerticesCommand(Document document, SelectionState selection) : Command
{
    private readonly SelectionState.Snapshot _before = selection.Capture();
    private readonly List<(HalfEdgeMesh Mesh, MeshPatch Patch)> _patches = [];

    public override string Name => "Dissolve Vertex";

    public override void Execute()
    {
        try
        {
            foreach (MeshSelectionGroup group in _before.MeshSelections)
            {
                HalfEdgeMesh mesh =
                    document.FindMesh(group.MeshId)
                    ?? throw new ArgumentException("A selected mesh no longer exists.");
                VertexID[] vertices = group.ComponentIds.Select(id => new VertexID(id)).ToArray();
                _patches.Add((mesh, mesh.DissolveVertices(vertices)));
            }
        }
        catch
        {
            RevertPatches();
            throw;
        }

        selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Vertex));
        NotifyGeometryChanged();
    }

    public override void Undo()
    {
        RevertPatches();
        selection.Apply(_before);
        NotifyGeometryChanged();
    }

    private void RevertPatches()
    {
        for (int index = _patches.Count - 1; index >= 0; index--)
        {
            (HalfEdgeMesh mesh, MeshPatch patch) = _patches[index];
            mesh.Revert(patch);
        }
        _patches.Clear();
    }

    private void NotifyGeometryChanged()
    {
        foreach (MeshSelectionGroup group in _before.MeshSelections)
        {
            document.MarkMeshGeometryDirty(group.MeshId);
        }
    }
}
