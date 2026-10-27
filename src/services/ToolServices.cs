class ToolServices
{
    public readonly PickingService pickingService = new();
    public readonly EditorVisualService editorVisualService = new();
    public readonly CommandStack commandStack;

    public ToolServices(CommandStack commandStack)
    {
        this.commandStack = commandStack;
    }
}
