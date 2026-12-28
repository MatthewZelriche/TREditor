using System;
using System.Collections.Generic;
using Godot;

public partial class MainViewportArea : TilingPaneContainer<AppViewport>
{
    private readonly HashSet<AppSubViewport> _viewports = [];
    private FpsCameraController? _lookCamera;
    private MarginContainer _failureToast = null!;
    private Label _failureMessage = null!;
    private Timer _failureTimer = null!;

    public event Action<ViewportInputEvent>? InputReceived;
    internal event Action? CameraLookStarted;
    internal event Action? ViewportMouseExited;
    public event Action<AppSubViewport>? ViewportAdded;
    public event Action<AppSubViewport>? ViewportRemoved;

    public IReadOnlyCollection<AppSubViewport> Viewports => _viewports;
    internal bool IsCameraLooking => _lookCamera is { IsLooking: true };
    internal Func<InputEvent, bool>? ToolMouseShortcut { get; set; }

    public MainViewportArea()
        : base(CreateViewport) { }

    public override void _Ready()
    {
        SetRootPane(CreatePane());

        _failureToast = new MarginContainer
        {
            Name = "ToolFailureToast",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            ZIndex = 10,
        };
        _failureToast.AddThemeConstantOverride("margin_bottom", 12);
        PanelContainer panel = new()
        {
            Name = "Panel",
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkEnd,
        };
        StyleBoxFlat background = new() { BgColor = new Color(0.16f, 0.17f, 0.19f, 0.97f) };
        background.SetCornerRadiusAll(6);
        background.SetContentMarginAll(10);
        panel.AddThemeStyleboxOverride("panel", background);
        _failureMessage = new Label
        {
            Name = "Message",
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        panel.AddChild(_failureMessage);
        _failureToast.AddChild(panel);
        _failureTimer = new Timer { WaitTime = 4, OneShot = true };
        _failureTimer.Timeout += ClearToolFailure;
        _failureToast.AddChild(_failureTimer);
        AddChild(_failureToast);
        _failureToast.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Resized += UpdateToastWidth;
    }

    internal void ShowToolFailure(string reason)
    {
        _failureMessage.Text = reason;
        UpdateToastWidth();
        _failureToast.Show();
        _failureTimer.Start();
    }

    internal void ClearToolFailure()
    {
        _failureTimer.Stop();
        _failureToast.Hide();
    }

    private void UpdateToastWidth() =>
        _failureMessage.CustomMinimumSize = new Vector2(Mathf.Clamp(Size.X - 44, 60, 420), 0);

    private static AppViewport CreateViewport()
    {
        PackedScene scene = GD.Load<PackedScene>("res://src/ui/viewport_area/Viewport.tscn");
        return scene.Instantiate<AppViewport>();
    }

    protected override void OnPaneAdded(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived += OnViewportInputReceived;
        pane.Content.MouseExited += OnViewportMouseExited;
        pane.Content.TryRightMouseShortcut = TryMouseShortcut;
        AppSubViewport viewport = pane.Content.GetNode<AppSubViewport>("SubViewport");
        viewport.GetNode<FpsCameraController>("Camera3D").LookStarted += OnCameraLookStarted;
        _viewports.Add(viewport);
        ViewportAdded?.Invoke(viewport);
    }

    protected override void OnPaneRemoved(TilingContainerPane<AppViewport> pane)
    {
        pane.Content.InputReceived -= OnViewportInputReceived;
        pane.Content.MouseExited -= OnViewportMouseExited;
        pane.Content.TryRightMouseShortcut = null;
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

    private void OnViewportMouseExited() => ViewportMouseExited?.Invoke();

    private void OnViewportInputReceived(ViewportInputEvent @event)
    {
        if (
            IsCameraLooking
            && @event.InputEvent
                is (
                    InputEventMouseMotion
                    or InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
                )
        )
        {
            return;
        }

        if (
            @event.InputEvent is InputEventMouseButton { ButtonIndex: not MouseButton.Right } button
            && TryMouseShortcut(button)
        )
        {
            @event.SourceViewport?.SetInputAsHandled();
            return;
        }
        InputReceived?.Invoke(@event);
    }

    private bool TryMouseShortcut(InputEventMouseButton button) =>
        !IsCameraLooking && ToolMouseShortcut?.Invoke(button) == true;
}
