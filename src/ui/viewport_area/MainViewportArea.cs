using System;
using System.Collections.Generic;
using Godot;

public partial class MainViewportArea : TilingPaneContainer<AppViewport>
{
    private readonly HashSet<AppSubViewport> _viewports = [];
    private FpsCameraController? _lookCamera;

    public event Action<ViewportInputEvent>? InputReceived;
    internal event Action? CameraLookStarted;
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
        viewport.GetNode<FpsCameraController>("Camera3D").LookStarted += OnCameraLookStarted;
        _viewports.Add(viewport);
        ViewportAdded?.Invoke(viewport);
    }

    protected override void OnPaneRemoved(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived -= OnViewportInputReceived;
        AppSubViewport viewport = pane.Content.GetNode<AppSubViewport>("SubViewport");
        FpsCameraController camera = viewport.GetNode<FpsCameraController>("Camera3D");
        camera.LookStarted -= OnCameraLookStarted;
        if (ReferenceEquals(_lookCamera, camera))
        {
            _lookCamera = null;
        }
        _viewports.Remove(viewport);
        ViewportRemoved?.Invoke(viewport);
    }

    private void OnCameraLookStarted(FpsCameraController camera)
    {
        _lookCamera = camera;
        CameraLookStarted?.Invoke();
    }

    private void OnViewportInputReceived(ViewportInputEvent @event)
    {
        if (
            _lookCamera is { IsLooking: true }
            && @event.InputEvent is (
                InputEventMouseMotion
                or InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
            )
        )
        {
            return;
        }

        InputReceived?.Invoke(@event);
    }
}
