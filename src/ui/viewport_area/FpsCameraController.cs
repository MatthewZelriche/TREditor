using System;
using Godot;

// While holding the right mouse button, move with the camera keybindings (WASD by default), look
// with the mouse, and hold Shift to move faster. Escape releases the mouse.
public partial class FpsCameraController : Camera3D
{
    [Export]
    public float MoveSpeed { get; set; } = 8f;

    [Export]
    public float FastMoveMultiplier { get; set; } = 3f;

    [Export]
    public float LookSensitivity { get; set; } = 0.003f;

    private const float MinPitch = -Mathf.Pi / 2f + 0.01f;
    private const float MaxPitch = Mathf.Pi / 2f - 0.01f;

    private float _yaw;
    private float _pitch;
    private bool _looking;
    private Input.MouseModeEnum _previousMouseMode;
    private SubViewportContainer? _container;
    private Window? _window;

    internal bool IsLooking => _looking;
    internal event Action<FpsCameraController>? LookStarted;

    public override void _Ready()
    {
        _pitch = Mathf.Clamp(Rotation.X, MinPitch, MaxPitch);
        _yaw = Rotation.Y;
        Rotation = new Vector3(_pitch, _yaw, 0f);

        if (GetViewport().GetParent() is not SubViewportContainer container)
        {
            return;
        }

        _container = container;
        container.GuiInput += OnContainerGuiInput;

        // Captured mouse motion is delivered to the window, not to this SubViewport.
        _window = GetWindow();
        _window.WindowInput += OnWindowInput;
    }

    public override void _ExitTree()
    {
        EndLook();
        if (_container is not null)
        {
            _container.GuiInput -= OnContainerGuiInput;
        }

        if (_window is not null)
        {
            _window.WindowInput -= OnWindowInput;
            _window = null;
        }
    }

    public override void _Process(double delta)
    {
        if (_looking && (!Input.IsMouseButtonPressed(MouseButton.Right) || !GetWindow().HasFocus()))
        {
            EndLook();
        }

        if (!_looking)
        {
            return;
        }

        Move((float)delta);
    }

    private void OnWindowInput(InputEvent @event)
    {
        if (!_looking)
        {
            return;
        }

        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false })
        {
            EndLook();
            _window?.SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            EndLook();
            _window?.SetInputAsHandled();
            return;
        }

        if (@event is not InputEventMouseMotion motion)
        {
            return;
        }

        _yaw -= motion.ScreenRelative.X * LookSensitivity;
        _pitch = Mathf.Clamp(
            _pitch - motion.ScreenRelative.Y * LookSensitivity,
            MinPitch,
            MaxPitch
        );
        Rotation = new Vector3(_pitch, _yaw, 0f);
        _window?.SetInputAsHandled();
    }

    private void OnContainerGuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Right } button)
        {
            return;
        }

        if (button.Pressed)
        {
            if ((_container as AppViewport)?.TryRightMouseShortcut?.Invoke(button) != true)
            {
                BeginLook();
            }
        }
        else
        {
            EndLook();
        }

        _container?.AcceptEvent();
    }

    private void BeginLook()
    {
        if (_looking)
        {
            return;
        }

        _looking = true;
        _previousMouseMode = Input.MouseMode;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        _container?.GrabFocus();
        LookStarted?.Invoke(this);
    }

    private void EndLook()
    {
        if (!_looking)
        {
            return;
        }

        _looking = false;
        Input.MouseMode = _previousMouseMode;
    }

    private void Move(float delta)
    {
        Basis basis = GlobalBasis;
        Vector3 direction = Vector3.Zero;
        if (Input.IsActionPressed(AppActions.CameraForward.Id))
        {
            direction -= basis.Z;
        }
        if (Input.IsActionPressed(AppActions.CameraBack.Id))
        {
            direction += basis.Z;
        }
        if (Input.IsActionPressed(AppActions.CameraRight.Id))
        {
            direction += basis.X;
        }
        if (Input.IsActionPressed(AppActions.CameraLeft.Id))
        {
            direction -= basis.X;
        }

        if (direction.LengthSquared() == 0f)
        {
            return;
        }

        float speed = MoveSpeed * (Input.IsPhysicalKeyPressed(Key.Shift) ? FastMoveMultiplier : 1f);
        GlobalPosition += direction.Normalized() * speed * delta;
    }
}
