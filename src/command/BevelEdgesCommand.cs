using System;
using System.Diagnostics;
using TREditor.Mesh;

internal sealed class BevelEdgesCommand(
    Document document,
    ToolController tools,
    BevelTool tool,
    BevelPreviewSession visit
) : ApplyInteractivePreviewCommand(tools, tool, visit)
{
    private readonly BevelOptions _options = visit.Options;
    private readonly int _appliedHistoryPosition = visit.HistoryPosition;
    private MeshPatch[]? _patches;

    public override string Name => "Bevel Edges";

    protected override void CommitPreviewGeometry() => _patches = visit.CommitRecording();

    protected override void RevertAppliedGeometry()
    {
        Debug.Assert(_patches is not null);
        for (int index = 0; index < visit.Targets.Length; index++)
        {
            visit.Targets[index].Mesh.Revert(_patches[index]);
        }
        _patches = null;

        visit.RestoreHistoryPosition(_appliedHistoryPosition);
    }

    protected override void ReplayAppliedGeometry()
    {
        visit.RollbackRecording();
        if (
            BevelRecording.TryBegin(visit.Targets, _options, out BevelRecording? recording) is
            { } error
        )
        {
            throw new InvalidOperationException(error);
        }
        _patches = recording!.Commit();
    }

    protected override void PublishCommittedGeometry()
    {
        foreach (BevelTarget target in visit.Targets)
        {
            document.MarkMeshGeometryDirty(target.MeshId);
        }
    }
}
