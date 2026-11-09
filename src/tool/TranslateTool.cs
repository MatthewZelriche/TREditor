using System;
using Godot;

class TransformTool : ToolBase
{
    // App-level Services.
    private readonly CommandStack _commands;
    private readonly SelectionState _selection;
    private readonly PickingService _picking;

    public override string Name => "Transform";
    public override SelectionMode SupportedModes => AllSelectionModes;

    public TransformTool(CommandStack commands, SelectionState selection, PickingService picking)
    {
        _commands = commands;
        _selection = selection;
        _picking = picking;
    }

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        if (
            _selection.Mode != SelectionMode.Object
            || @event.Ray is not { } ray
            || @event.InputEvent
                is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
            || _picking.PickObject(ray) is not { } hit
        )
        {
            return;
        }

        if (!IsOnlySelectedObject(hit.MeshId))
        {
            _commands.Execute(
                new SelectionChangedCommand(
                    _selection,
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
        return _selection.MeshSelections.Length == 1
            && _selection.MeshSelections[0].MeshId == meshId;
    }
}
