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
