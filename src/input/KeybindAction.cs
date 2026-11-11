using System.Collections.Generic;
using Godot;

// An InputMap action the user can rebind.
public sealed record KeybindAction(
    StringName Id,
    string DisplayName,
    InputEventWithModifiers? DefaultBinding
);

// The rebindable actions of the application.
public static class AppActions
{
    public static readonly StringName Undo = "edit_undo";
    public static readonly StringName Redo = "edit_redo";
    public static readonly StringName CameraForward = "camera_forward";
    public static readonly StringName CameraBack = "camera_back";
    public static readonly StringName CameraLeft = "camera_left";
    public static readonly StringName CameraRight = "camera_right";
    public static readonly StringName TransformRotate = "transform_rotate";
    public static readonly StringName TransformTranslate = "transform_translate";
    public static readonly StringName TransformScale = "transform_scale";

    public static IReadOnlyList<KeybindAction> All { get; } =
    [
        new(Undo, "Undo", new InputEventKey { PhysicalKeycode = Key.Z, CtrlPressed = true }),
        new(Redo, "Redo", new InputEventKey { PhysicalKeycode = Key.Y, CtrlPressed = true }),
        new(CameraForward, "Camera Forward", new InputEventKey { PhysicalKeycode = Key.W }),
        new(CameraBack, "Camera Back", new InputEventKey { PhysicalKeycode = Key.S }),
        new(CameraLeft, "Camera Left", new InputEventKey { PhysicalKeycode = Key.A }),
        new(CameraRight, "Camera Right", new InputEventKey { PhysicalKeycode = Key.D }),
        new(TransformRotate, "Rotate Gizmo", new InputEventKey { PhysicalKeycode = Key.R }),
        new(TransformTranslate, "Translate Gizmo", new InputEventKey { PhysicalKeycode = Key.T }),
        new(TransformScale, "Scale Gizmo", new InputEventKey { PhysicalKeycode = Key.Y }),
    ];
}
