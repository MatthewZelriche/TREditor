using Godot;

class ToolServices
{
    public readonly PickingService pickingService = new();
    public readonly EditorVisualService editorVisualService;
    public readonly CommandStack commandStack;

    public ToolServices(CommandStack commandStack, Node3D visualRoot)
    {
        this.commandStack = commandStack;
        editorVisualService = new EditorVisualService(visualRoot);
    }
}
