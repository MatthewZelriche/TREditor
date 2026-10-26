using Godot;

class Services
{
    public readonly PickingService pickingService = new();
    public readonly CommandStack commandStack;
    public readonly RenderService renderService;

    public Services(CommandStack commandStack, Document document, Node3D renderRoot)
    {
        this.commandStack = commandStack;
        renderService = new RenderService(renderRoot, document);
    }

    public void SetDocument(Document document)
    {
        commandStack.SetDocument(document);
        renderService.SetDocument(document);
    }
}
