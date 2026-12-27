using System;
using Godot;

public partial class AppViewport : SubViewportContainer
{
    public event Action<ViewportInputEvent>? InputReceived;
    internal Func<InputEventMouseButton, bool>? TryRightMouseShortcut { get; set; }

    internal void BroadcastInput(ViewportInputEvent @event)
    {
        InputReceived?.Invoke(@event);
    }
}
