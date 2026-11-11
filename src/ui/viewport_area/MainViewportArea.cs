using System;
using System.Collections.Generic;
using Godot;

public partial class MainViewportArea : TilingPaneContainer<AppViewport>
{
    private readonly HashSet<AppSubViewport> _viewports = [];

    public event Action<ViewportInputEvent>? InputReceived;
    public event Action<AppSubViewport>? ViewportAdded;
    public event Action<AppSubViewport>? ViewportRemoved;

    public IReadOnlyCollection<AppSubViewport> Viewports => _viewports;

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
        AppSubViewport viewport = pane.Content.GetNode<AppSubViewport>("SubViewport");
        _viewports.Add(viewport);
        ViewportAdded?.Invoke(viewport);
    }

    protected override void OnPaneRemoved(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived -= OnViewportInputReceived;
        AppSubViewport viewport = pane.Content.GetNode<AppSubViewport>("SubViewport");
        _viewports.Remove(viewport);
        ViewportRemoved?.Invoke(viewport);
    }

    private void OnViewportInputReceived(ViewportInputEvent @event)
    {
        InputReceived?.Invoke(@event);
    }
}
