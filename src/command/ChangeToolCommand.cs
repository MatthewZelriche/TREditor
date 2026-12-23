using System;

internal sealed class ChangeToolCommand(ToolController tools, Type beforeToolType, ToolBase nextTool)
    : Command
{
    private readonly Type _afterToolType = nextTool.GetType();

    public override string Name { get; } = $"Switch to {nextTool.Name}";

    public override void Execute() => tools.SetActiveTool(_afterToolType);

    public override void Undo() => tools.SetActiveTool(beforeToolType);
}
