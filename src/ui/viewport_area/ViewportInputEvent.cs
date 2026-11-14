using Godot;

public readonly record struct Ray(Vector3 Origin, Vector3 Direction);

public readonly record struct ComponentPickQuery(
    Ray Ray,
    Camera3D Camera,
    Vector2 ScreenPosition
);

public readonly record struct ViewportInputEvent(
    Ray? Ray,
    InputEvent InputEvent,
    SubViewport? SourceViewport = null,
    ComponentPickQuery? ComponentPick = null
);
