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
    public event Action? PreferencesRequested;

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
            case SettingsMenuItem.Preferences:
                PreferencesRequested?.Invoke();
                break;
        }
    }
}
