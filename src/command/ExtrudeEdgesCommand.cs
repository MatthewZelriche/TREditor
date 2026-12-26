using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;

internal readonly record struct EdgeExtrusion(
    MeshSelectionGroup Selection,
    IReadOnlyDictionary<VertexID, Vector3> Positions
)
{
    public Guid MeshId => Selection.MeshId;

    public bool TryApply(HalfEdgeMesh mesh, Span<ulong> resultEdges = default) =>
        mesh.TryExtrudeBoundaryEdges(Selection.ComponentIds.AsSpan(), Positions, resultEdges);
}

internal sealed class ExtrudeEdgesCommand(
    Document document,
    SelectionState selection,
    EdgeExtrusion[] extrusions
) : Command
{
    private readonly SelectionState.Snapshot _before = selection.Capture();
    private MeshPatch[]? _patches;

    public override string Name =>
        _before.MeshSelections.Length == 1 && _before.MeshSelections[0].Count == 1
            ? "Extrude Edge"
            : "Extrude Edges";

    public override void Execute()
    {
        MeshRecording[] recordings = new MeshRecording[extrusions.Length];
        MeshSelectionGroup[] outerEdges = new MeshSelectionGroup[extrusions.Length];
        try
        {
            for (int index = 0; index < extrusions.Length; index++)
            {
                EdgeExtrusion extrusion = extrusions[index];
                HalfEdgeMesh mesh = document.GetMesh(extrusion.MeshId);
                recordings[index] = mesh.BeginRecording();
                ulong[] edges = new ulong[extrusion.Selection.Count];
                if (!extrusion.TryApply(mesh, edges))
                {
                    throw new InvalidOperationException(
                        "The selected edges cannot be extruded to those positions."
                    );
                }
                outerEdges[index] = new MeshSelectionGroup(extrusion.MeshId, edges);
            }

            _patches = new MeshPatch[recordings.Length];
            for (int index = 0; index < recordings.Length; index++)
            {
                _patches[index] = recordings[index].Commit();
            }
        }
        finally
        {
            foreach (MeshRecording? recording in recordings)
            {
                recording?.Dispose();
            }
        }

        selection.Apply(new SelectionState.Snapshot(SelectionMode.Edge, outerEdges));
        NotifyGeometryChanged();
    }

    public override void Undo()
    {
        Debug.Assert(_patches is not null);
        for (int index = 0; index < extrusions.Length; index++)
        {
            document.GetMesh(extrusions[index].MeshId).Revert(_patches[index]);
        }
        _patches = null;
        selection.Apply(_before);
        NotifyGeometryChanged();
    }

    private void NotifyGeometryChanged()
    {
        foreach (EdgeExtrusion extrusion in extrusions)
        {
            document.MarkMeshGeometryDirty(extrusion.MeshId);
        }
    }
}
