using System;
using System.Diagnostics;
using TREditor.Mesh;

internal sealed class BevelEdgesCommand(
    Document document,
    ToolController tools,
    BevelPreviewSession visit
) : Command
{
    private readonly BevelOptions _options = visit.Options;
    private readonly int _appliedHistoryPosition = visit.HistoryPosition;
    private MeshPatch[]? _patches;

    public override string Name => "Bevel Edges";

    internal override bool HandlesActivePreview(InteractivePreviewSession session) =>
        ReferenceEquals(session, visit);

    public override void Execute()
    {
        _patches = visit.CommitRecording();
        FinishApply();
    }

    public override void Undo()
    {
        Debug.Assert(_patches is not null);
        for (int index = 0; index < visit.Targets.Length; index++)
        {
            visit.Targets[index].Mesh.Revert(_patches[index]);
        }
        _patches = null;

        visit.RestoreHistoryPosition(_appliedHistoryPosition);
        tools.SetActiveTool(new ToolActivation(typeof(BevelTool), visit));
    }

    public override void Redo()
    {
        visit.RollbackRecording();
        if (BevelRecording.TryBegin(visit.Targets, _options, out BevelRecording? recording) is { } error)
        {
            throw new InvalidOperationException(error);
        }
        _patches = recording!.Commit();
        FinishApply();
    }

    private void FinishApply()
    {
        foreach (BevelTarget target in visit.Targets)
        {
            document.MarkMeshGeometryDirty(target.MeshId);
        }
        tools.SetActiveTool(new ToolActivation(typeof(TransformTool)));
    }
}
