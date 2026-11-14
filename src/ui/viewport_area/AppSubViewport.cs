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
        Ray? ray = null;
        ComponentPickQuery? componentPick = null;
        if (@event is InputEventMouse mouseEvent && GetCamera3D() is { } camera)
        {
            ray = new Ray(
                camera.ProjectRayOrigin(mouseEvent.Position),
                camera.ProjectRayNormal(mouseEvent.Position)
            );
            componentPick = new ComponentPickQuery(ray.Value, camera, mouseEvent.Position);
        }
        _appViewport.BroadcastInput(new ViewportInputEvent(ray, @event, this, componentPick));
    }
}
