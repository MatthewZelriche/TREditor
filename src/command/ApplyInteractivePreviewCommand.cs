using System;

internal abstract class ApplyInteractivePreviewCommand(
    ToolController tools,
    InteractivePreviewTool tool,
    InteractivePreviewSession visit
) : Command
{
    private readonly SelectionState.Snapshot _originalSelection = tools.Selection.Capture();

    internal sealed override bool HandlesActivePreview(InteractivePreviewSession session) =>
        ReferenceEquals(session, visit);

    public sealed override void Execute()
    {
        CommitPreviewGeometry();
        FinishApply();
    }

    public sealed override void Undo()
    {
        RevertAppliedGeometry();
        tools.SetActiveTool(new ToolActivation(tool.GetType(), visit), _originalSelection);
    }

    public sealed override void Redo()
    {
        ReplayAppliedGeometry();
        FinishApply();
    }

    protected abstract void CommitPreviewGeometry();
    protected abstract void RevertAppliedGeometry();
    protected abstract void ReplayAppliedGeometry();

    protected virtual void PublishCommittedGeometry() { }

    protected void RestoreOriginalSelection() => tools.Selection.Apply(_originalSelection);

    private void FinishApply()
    {
        tools.Selection.Apply(tool.GetAppliedSelection(visit, _originalSelection));
        PublishCommittedGeometry();
        tools.SetActiveTool(new ToolActivation(typeof(TransformTool)));
    }
}
