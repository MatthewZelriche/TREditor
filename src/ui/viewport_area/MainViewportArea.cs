using System;
using Godot;

public partial class MainViewportArea : TilingPaneContainer<AppViewport>
{
    public event Action<ViewportInputEvent>? InputReceived;

    public MainViewportArea()
        : base(CreateViewport) { }

    public override void _Ready()
    {
        SetRootPane(CreatePane());
    }

    private static AppViewport CreateViewport()
    {
        PackedScene scene = GD.Load<PackedScene>("res://scenes/Viewport.tscn");
        return scene.Instantiate<AppViewport>();
    }

    protected override void OnPaneAdded(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived += OnViewportInputReceived;
    }

    protected override void OnPaneRemoved(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived -= OnViewportInputReceived;
    }

    private void OnViewportInputReceived(ViewportInputEvent @event)
    {
        InputReceived?.Invoke(@event);
    }
}
