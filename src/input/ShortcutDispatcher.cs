using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

// Dispatches global, tool-agnostic InputMap actions to their registered handlers.
public sealed class ShortcutDispatcher
{
    private readonly List<(StringName ActionId, Action Handler, bool AllowEcho)> _shortcuts = [];

    public void Register(StringName actionId, Action handler, bool allowEcho = false)
    {
        Debug.Assert(InputMap.HasAction(actionId));
        _shortcuts.Add((actionId, handler, allowEcho));
    }

    // Returns true when event triggered a registered action.
    public bool TryDispatch(InputEvent @event)
    {
        foreach ((StringName actionId, Action handler, bool allowEcho) in _shortcuts)
        {
            if (@event.IsActionPressed(actionId, allowEcho, exactMatch: true))
            {
                handler();
                return true;
            }
        }
        return false;
    }
}
