using Godot;

public partial class WindowResizeFrame : Control
{
    private readonly Control[] _handles = new Control[8];
    private Window? _window;

    public override void _Ready()
    {
        _handles[0] = BindHandle("EdgeLeft", DisplayServer.WindowResizeEdge.Left);
        _handles[1] = BindHandle("EdgeRight", DisplayServer.WindowResizeEdge.Right);
        _handles[2] = BindHandle("EdgeTop", DisplayServer.WindowResizeEdge.Top);
        _handles[3] = BindHandle("EdgeBottom", DisplayServer.WindowResizeEdge.Bottom);
        _handles[4] = BindHandle("CornerTopLeft", DisplayServer.WindowResizeEdge.TopLeft);
        _handles[5] = BindHandle("CornerTopRight", DisplayServer.WindowResizeEdge.TopRight);
        _handles[6] = BindHandle("CornerBottomLeft", DisplayServer.WindowResizeEdge.BottomLeft);
        _handles[7] = BindHandle("CornerBottomRight", DisplayServer.WindowResizeEdge.BottomRight);

        _window = GetWindow();
        _window.SizeChanged += UpdateHandleMouseFilter;
        UpdateHandleMouseFilter();
    }

    public override void _ExitTree()
    {
        if (_window is not null)
        {
            _window.SizeChanged -= UpdateHandleMouseFilter;
        }
    }

    private Control BindHandle(string path, DisplayServer.WindowResizeEdge edge)
    {
        Control handle = GetNode<Control>(path);
        handle.GuiInput += @event => OnHandleGuiInput(@event, edge);
        return handle;
    }

    private void UpdateHandleMouseFilter()
    {
        MouseFilterEnum filter = CanResize() ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        foreach (Control handle in _handles)
        {
            handle.MouseFilter = filter;
        }
    }

    private void OnHandleGuiInput(InputEvent @event, DisplayServer.WindowResizeEdge edge)
    {
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            return;
        }

        if (_window is null || !CanResize())
        {
            return;
        }

        _window.StartResize(edge);
        AcceptEvent();
    }

    private bool CanResize()
    {
        if (_window is null)
        {
            return false;
        }

        return !_window.Unresizable
            && _window.Mode
                is not (
                    Window.ModeEnum.Maximized
                    or Window.ModeEnum.Fullscreen
                    or Window.ModeEnum.ExclusiveFullscreen
                );
    }
}
