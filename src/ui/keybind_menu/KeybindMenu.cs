using System.Collections.Generic;
using System.Linq;
using Godot;

// Lists the rebindable actions and lets the user capture a new key or mouse button for each.
public partial class KeybindMenu : AcceptDialog
{
    private const string CapturePrompt = "Press a key or mouse button...";
    private const string UnboundText = "Unbound";
    private const string KeybindingsPath = "user://keybinds.cfg";

    private readonly Dictionary<StringName, Button> _bindingButtons = [];
    private Keybindings _keybindings = null!;
    private GridContainer _rows = null!;
    private ConfirmationDialog _conflictDialog = null!;

    private KeybindAction? _capturingAction;
    private (
        KeybindAction Action,
        InputEventWithModifiers Binding
    )? _pendingConflict;

    public Keybindings CurrentBindings => _keybindings;

    public override void _Ready()
    {
        _keybindings = Keybindings.LoadOrCreate(AppActions.All, KeybindingsPath);
        _keybindings.Changed += RefreshBindingTexts;

        _rows = GetNode<GridContainer>("Content/Scroll/Rows");
        _conflictDialog = GetNode<ConfirmationDialog>("ConflictDialog");
        GetNode<Button>("Content/ResetAll").Pressed += () => _keybindings.ResetToDefaults();

        _conflictDialog.Confirmed += OnConflictConfirmed;
        _conflictDialog.Canceled += () => _pendingConflict = null;
        VisibilityChanged += () =>
        {
            if (!Visible)
            {
                EndCapture();
            }
        };

        foreach (KeybindAction action in _keybindings.Actions)
        {
            _rows.AddChild(
                new Label
                {
                    Text = GetActionLabel(action),
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                }
            );

            Button bindingButton = new() { CustomMinimumSize = new Vector2(200, 0) };
            bindingButton.Pressed += () => BeginCapture(action);
            _bindingButtons[action.Id] = bindingButton;
            _rows.AddChild(bindingButton);

            Button clearButton = new() { Text = "Clear" };
            clearButton.Pressed += () => _keybindings.SetBinding(action.Id, null);
            _rows.AddChild(clearButton);

            Button resetButton = new() { Text = "Reset" };
            resetButton.Pressed += () => RequestBinding(action, action.DefaultBinding);
            _rows.AddChild(resetButton);
        }

        RefreshBindingTexts();
    }

    public override void _Input(InputEvent @event)
    {
        if (_capturingAction is not { } action)
        {
            return;
        }

        if (IsCancelEvent(@event))
        {
            EndCapture();
            SetInputAsHandled();
            return;
        }

        if (Keybindings.BindingFromEvent(@event) is not { } binding)
        {
            // Keep modifier presses from reaching the focused button while capturing.
            if (@event is InputEventKey or InputEventMouseButton)
            {
                SetInputAsHandled();
            }
            return;
        }

        EndCapture();
        SetInputAsHandled();
        RequestBinding(action, binding);
    }

    private static bool IsCancelEvent(InputEvent @event)
    {
        bool isCancelInput =
            @event
            is InputEventKey { Keycode: Key.Escape, Pressed: true }
                or InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true };
        return isCancelInput
            && @event
                is InputEventWithModifiers
                {
                    CtrlPressed: false,
                    ShiftPressed: false,
                    AltPressed: false,
                    MetaPressed: false,
                };
    }

    private void BeginCapture(KeybindAction action)
    {
        // End any in-progress capture
        EndCapture();

        _capturingAction = action;
        _bindingButtons[action.Id].Text = CapturePrompt;
        // Escape cancels the capture instead of closing the dialog.
        DialogCloseOnEscape = false;
    }

    private void EndCapture()
    {
        if (_capturingAction is null)
        {
            return;
        }

        _capturingAction = null;
        DialogCloseOnEscape = true;
        RefreshBindingTexts();
    }

    private void RequestBinding(KeybindAction action, InputEventWithModifiers? binding)
    {
        if (binding is null)
        {
            _keybindings.SetBinding(action.Id, null);
            return;
        }

        KeybindAction[] conflicts = _keybindings.FindConflicts(action, binding);
        if (conflicts.Length == 0)
        {
            _keybindings.SetBinding(action.Id, binding);
            return;
        }

        _pendingConflict = (action, binding);
        string affectedActions = string.Join(", ", conflicts.Select(GetActionLabel));
        _conflictDialog.DialogText =
            $"{Keybindings.GetDisplayText(binding)} is already bound to {affectedActions}.\n\n"
            + $"Bind it to {GetActionLabel(action)} and clear those bindings?";
        _conflictDialog.PopupCentered();
    }

    private void OnConflictConfirmed()
    {
        if (_pendingConflict is not { } conflict)
        {
            return;
        }

        _pendingConflict = null;
        _keybindings.SetBinding(conflict.Action.Id, conflict.Binding);
    }

    private static string GetActionLabel(KeybindAction action) =>
        action.Modes == EditorTool.AllSelectionModes
            ? action.DisplayName
            : $"{action.DisplayName} ({action.Modes})";

    private void RefreshBindingTexts()
    {
        foreach (KeybindAction action in _keybindings.Actions)
        {
            if (action != _capturingAction)
            {
                _bindingButtons[action.Id].Text = _keybindings.GetBinding(action.Id) is { } binding
                    ? Keybindings.GetDisplayText(binding)
                    : UnboundText;
            }
        }
    }
}
