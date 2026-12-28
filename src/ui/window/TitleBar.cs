using Godot;

public partial class TitleBar : PanelContainer
{
    private Window? _window;
    private Button? _maximizeButton;

    public override void _Ready()
    {
        GetNode<Control>("Contents").MouseFilter = MouseFilterEnum.Ignore;
        GetNode<Control>("Contents/LeftSpacer").MouseFilter = MouseFilterEnum.Ignore;
        Label title = GetNode<Label>("Contents/Title");
        title.MouseFilter = MouseFilterEnum.Ignore;
        GetNode<Control>("Contents/RightSpacer").MouseFilter = MouseFilterEnum.Ignore;
        GuiInput += OnGuiInput;

        GetNode<Button>("Contents/Buttons/Minimize").Pressed += OnMinimizePressed;
        _maximizeButton = GetNode<Button>("Contents/Buttons/Maximize");
        _maximizeButton.Pressed += OnMaximizePressed;
        GetNode<Button>("Contents/Buttons/Close").Pressed += OnClosePressed;

        _window = GetWindow();
        if (_window != GetTree().Root)
        {
            title.Text = _window.Title;
        }
        _window.SizeChanged += UpdateMaximizeButton;
        UpdateMaximizeButton();
    }

    public override void _ExitTree()
    {
        if (_window is not null)
        {
            _window.SizeChanged -= UpdateMaximizeButton;
        }
    }

    // Currently handles only window movement on dragging titlebar
    private void OnGuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            return;
        }
        if (_window is null)
        {
            return;
        }

        // If we are maximized, dragging should unmaximize
        if (IsFullScreenMode(_window.Mode))
        {
            RestoreForDrag(_window);
            UpdateMaximizeButton();
        }

        DisplayServer.WindowStartDrag(_window.GetWindowId());
        AcceptEvent();
    }

    private static void RestoreForDrag(Window window)
    {
        int windowId = window.GetWindowId();
        Vector2I mouse = DisplayServer.MouseGetPosition();
        Vector2I origin = DisplayServer.WindowGetPosition(windowId);
        Vector2I size = DisplayServer.WindowGetSize(windowId);
        float ratio = size.X > 0 ? Mathf.Clamp((mouse.X - origin.X) / (float)size.X, 0f, 1f) : 0.5f;
        int grabOffsetY = mouse.Y - origin.Y;

        window.Mode = Window.ModeEnum.Windowed;

        Vector2I restoredSize = DisplayServer.WindowGetSize(windowId);
        window.Position = new Vector2I(
            mouse.X - Mathf.RoundToInt(ratio * restoredSize.X),
            mouse.Y - grabOffsetY
        );
    }

    private void OnMinimizePressed()
    {
        if (_window is null)
        {
            return;
        }

        _window.Mode = Window.ModeEnum.Minimized;
    }

    private void OnMaximizePressed()
    {
        if (_window is null)
        {
            return;
        }

        _window.Mode =
            _window.Mode == Window.ModeEnum.Windowed
                ? Window.ModeEnum.Maximized
                : Window.ModeEnum.Windowed;
        UpdateMaximizeButton();
    }

    private void OnClosePressed()
    {
        if (_window == GetTree().Root)
        {
            GetTree().Quit();
        }
        else
        {
            _window?.EmitSignal(Window.SignalName.CloseRequested);
        }
    }

    private static bool IsFullScreenMode(Window.ModeEnum currentMode)
    {
        // Godot 4.7.2 bug: Maximized gets internally converted to Fullscreen when borderless=true
        return currentMode
            is Window.ModeEnum.Maximized
                or Window.ModeEnum.Fullscreen
                or Window.ModeEnum.ExclusiveFullscreen;
    }

    private void UpdateMaximizeButton()
    {
        if (_maximizeButton is null || _window is null)
        {
            return;
        }

        _maximizeButton.Text = IsFullScreenMode(_window.Mode) ? "▣" : "□";
    }
}
