using Godot;

public partial class AppSubViewport : SubViewport
{
    private AppViewport _appViewport = null!;

    public override void _Ready()
    {
        _appViewport = (AppViewport)GetParent();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        _appViewport.BroadcastInput(new ViewportInputEvent(GetCamera3D(), @event));
    }
}
