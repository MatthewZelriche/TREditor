using System;
using Godot;

[TrTool]
class TransformTool : ToolBase
{
    public override string Name => "Transform";
    public override SelectionMode SupportedModes => AllSelectionModes;

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        if (
            _services.Selection.Mode != SelectionMode.Object
            || @event.Ray is not { } ray
            || @event.InputEvent
                is not InputEventMouseButton
                {
                    ButtonIndex: MouseButton.Left,
                    Pressed: true,
                }
            || _services.pickingService.PickObject(ray) is not { } hit
        )
        {
            return;
        }

        if (!IsOnlySelectedObject(hit.MeshId))
        {
            _services.Commands.Execute(
                new SelectionChangedCommand(
                    SelectionMode.Object,
                    new[] { new MeshSelectionGroup(hit.MeshId) }
                )
            );
        }

        GD.Print(
            $"Selected mesh {hit.MeshId:D} at {hit.Position} "
                + $"with normal {hit.Normal} (distance {hit.Distance:F3})."
        );
    }

    private bool IsOnlySelectedObject(Guid meshId)
    {
        SelectionState selection = _services.Selection;
        return selection.MeshSelections.Length == 1
            && selection.MeshSelections[0].MeshId == meshId;
    }
}
