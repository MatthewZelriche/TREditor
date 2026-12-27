using System;
using Godot;

// Owns the Edit menu and reports the user's requested history operations.
public partial class EditMenuController : PopupMenu
{
    private enum EditMenuItem
    {
        Undo,
        Redo,
    }

    public event Action? UndoRequested;
    public event Action? RedoRequested;

    public override void _Ready()
    {
        IdPressed += OnEditMenuItemPressed;
        SetHistory(null, null);
    }

    // Updates the Undo and Redo items to describe the next operations; null disables the item.
    public void SetHistory(string? undoName, string? redoName)
    {
        SetHistoryItem(EditMenuItem.Undo, "Undo", undoName);
        SetHistoryItem(EditMenuItem.Redo, "Redo", redoName);
    }

    // Shows each item's current binding. Activation is left to the shortcut dispatcher so mouse
    // bindings and key bindings behave the same.
    public void RefreshShortcuts(Keybindings keybindings)
    {
        SetActionShortcut(EditMenuItem.Undo, keybindings.GetBinding(AppActions.Undo.Id));
        SetActionShortcut(EditMenuItem.Redo, keybindings.GetBinding(AppActions.Redo.Id));
    }

    private void SetActionShortcut(EditMenuItem item, InputEventWithModifiers? binding)
    {
        int index = GetItemIndex((int)item);
        Shortcut shortcut = new();
        if (binding is not null)
        {
            // Physical bindings would display as e.g. "Z (Physical)" rather than the key's label.
            shortcut.Events = [Keybindings.ToDisplayEvent(binding)];
        }
        SetItemShortcut(index, shortcut);
        SetItemShortcutDisabled(index, true);
    }

    private void SetHistoryItem(EditMenuItem item, string verb, string? operationName)
    {
        int index = GetItemIndex((int)item);
        SetItemText(index, operationName is null ? verb : $"{verb} {operationName}");
        SetItemDisabled(index, operationName is null);
    }

    private void OnEditMenuItemPressed(long id)
    {
        switch ((EditMenuItem)id)
        {
            case EditMenuItem.Undo:
                UndoRequested?.Invoke();
                break;
            case EditMenuItem.Redo:
                RedoRequested?.Invoke();
                break;
        }
    }
}
