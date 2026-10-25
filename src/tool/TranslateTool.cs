using Godot;

[TrTool]
class TransformTool : ToolBase
{
    public override string Name => "Transform";
    public override SelectionMode SupportedModes => AllSelectionModes;

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        GD.Print("TRANSFORM: ", @event);
    }
}
