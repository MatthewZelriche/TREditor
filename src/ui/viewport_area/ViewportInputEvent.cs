using Godot;

public readonly record struct ViewportInputEvent(Camera3D? Camera, InputEvent InputEvent);
