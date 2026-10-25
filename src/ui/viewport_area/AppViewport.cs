using System;
using Godot;

public partial class AppViewport : SubViewportContainer
{
    public event Action<ViewportInputEvent>? InputReceived;

    internal void BroadcastInput(ViewportInputEvent @event)
    {
        InputReceived?.Invoke(@event);
    }
}
