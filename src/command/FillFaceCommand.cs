using System;
using System.Collections.Generic;
using System.Diagnostics;
using TREditor.Mesh;

internal readonly record struct BoundaryFillTarget(Guid MeshId, IReadOnlyList<BoundaryFill> Fills);

internal sealed class FillFaceCommand(Document document, BoundaryFillTarget[] targets) : Command
{
    private readonly MeshPatch?[] _patches = new MeshPatch?[targets.Length];

    public override string Name => "Fill Face";

    public override void Execute()
    {
        for (int index = 0; index < targets.Length; index++)
        {
            BoundaryFillTarget target = targets[index];
            _patches[index] = document.GetMesh(target.MeshId).FillBoundaries(target.Fills);
        }
        NotifyGeometryChanged();
    }

    public override void Undo()
    {
        for (int index = targets.Length - 1; index >= 0; index--)
        {
            MeshPatch? patch = _patches[index];
            Debug.Assert(patch is not null);
            document.GetMesh(targets[index].MeshId).Revert(patch);
            _patches[index] = null;
        }
        NotifyGeometryChanged();
    }

    private void NotifyGeometryChanged()
    {
        foreach (BoundaryFillTarget target in targets)
        {
            document.MarkMeshGeometryDirty(target.MeshId);
        }
    }
}
