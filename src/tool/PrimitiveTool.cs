using Godot;

[TrTool]
class PrimitiveTool : ToolBase
{
    public override string Name => "Create Primitive";

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        GD.Print("BLAH: ", @event);
    }
}
