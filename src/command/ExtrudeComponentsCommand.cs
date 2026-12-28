using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;

internal readonly record struct ComponentExtrusion(
    MeshSelectionGroup Selection,
    IReadOnlyDictionary<VertexID, Vector3> Positions
)
{
    public Guid MeshId => Selection.MeshId;

    public bool TryApply(HalfEdgeMesh mesh, SelectionMode mode, Span<ulong> result = default) =>
        mode switch
        {
            SelectionMode.Edge => mesh.TryExtrudeBoundaryEdges(
                Selection.ComponentIds.AsSpan(),
                Positions,
                result
            ),
            SelectionMode.Face => mesh.TryExtrudeFaces(
                Selection.ComponentIds.AsSpan(),
                Positions,
                result
            ),
            _ => throw new UnreachableException(),
        };
}

internal sealed class ExtrudeComponentsCommand(
    Document document,
    SelectionState selection,
    ComponentExtrusion[] extrusions
) : Command
{
    private readonly SelectionState.Snapshot _before = selection.Capture();
    private MeshPatch[]? _patches;

    public override string Name
    {
        get
        {
            string component = _before.Mode == SelectionMode.Edge ? "Edge" : "Face";
            return _before.MeshSelections is [{ Count: 1 }]
                ? $"Extrude {component}"
                : $"Extrude {component}s";
        }
    }

    public override void Execute()
    {
        MeshRecording[] recordings = new MeshRecording[extrusions.Length];
        MeshSelectionGroup[] resultSelection = new MeshSelectionGroup[extrusions.Length];
        try
        {
            for (int index = 0; index < extrusions.Length; index++)
            {
                ComponentExtrusion extrusion = extrusions[index];
                HalfEdgeMesh mesh = document.GetMesh(extrusion.MeshId);
                recordings[index] = mesh.BeginRecording();
                ulong[] result = new ulong[extrusion.Selection.Count];
                if (!extrusion.TryApply(mesh, _before.Mode, result))
                {
                    throw new InvalidOperationException(
                        "The selection cannot be extruded to those positions."
                    );
                }
                resultSelection[index] = new MeshSelectionGroup(extrusion.MeshId, result);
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

        selection.Apply(new SelectionState.Snapshot(_before.Mode, resultSelection));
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
        foreach (ComponentExtrusion extrusion in extrusions)
        {
            document.MarkMeshGeometryDirty(extrusion.MeshId);
        }
    }
}
