internal sealed class ChangeToolCommand(
    ToolController tools,
    ToolActivation before,
    ToolBase nextTool
)
    : Command
{
    private ToolActivation _after = new(nextTool.GetType());

    public override string Name { get; } = $"Switch to {nextTool.Name}";

    public override void Execute() => _after = tools.SetActiveTool(_after);

    public override void Undo() => tools.SetActiveTool(before);

    internal override bool HandlesActivePreview(InteractivePreviewSession session) => true;
}
