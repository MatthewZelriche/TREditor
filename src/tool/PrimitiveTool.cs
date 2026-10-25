using Godot;

[TrTool]
class PrimitiveTool : ToolBase
{
    public override string Name => "Create Primitive";
    public override SelectionMode SupportedModes => SelectionMode.Object;

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        GD.Print("Primitive: ", @event);
    }
}
