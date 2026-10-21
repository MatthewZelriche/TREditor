using Godot;

public partial class MainViewportArea : TilingPaneContainer<AppViewport>
{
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
}
