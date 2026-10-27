using System;
using Godot;

public partial class SettingsMenuController : PopupMenu
{
    private enum SettingsMenuItem
    {
        Keybindings,
        Preferences,
    }

    public event Action? KeybindingsRequested;

    public override void _Ready()
    {
        IdPressed += OnSettingsMenuItemPressed;
    }

    private void OnSettingsMenuItemPressed(long id)
    {
        switch ((SettingsMenuItem)id)
        {
            case SettingsMenuItem.Keybindings:
                KeybindingsRequested?.Invoke();
                break;
        }
    }
}
