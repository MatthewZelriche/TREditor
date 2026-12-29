using System.Collections.Generic;
using Godot;

// An InputMap action the user can rebind.
public sealed record KeybindAction(
    StringName Id,
    string DisplayName,
    InputEventWithModifiers? DefaultBinding,
    SelectionMode Modes = EditorTool.AllSelectionModes
);

// The rebindable actions of the application.
public static class AppActions
{
    public static readonly KeybindAction Save = Keyboard("file_save", "Save", Key.S, ctrl: true);

    public static readonly KeybindAction Undo = Keyboard("edit_undo", "Undo", Key.Z, ctrl: true);
    public static readonly KeybindAction Redo = Keyboard("edit_redo", "Redo", Key.Y, ctrl: true);
    public static readonly KeybindAction Delete = Keyboard(
        "edit_delete",
        "Delete Selection",
        Key.Delete
    );

    public static readonly KeybindAction CameraForward = Keyboard(
        "camera_forward",
        "Camera Forward",
        Key.W
    );
    public static readonly KeybindAction CameraBack = Keyboard("camera_back", "Camera Back", Key.S);
    public static readonly KeybindAction CameraLeft = Keyboard("camera_left", "Camera Left", Key.A);
    public static readonly KeybindAction CameraRight = Keyboard(
        "camera_right",
        "Camera Right",
        Key.D
    );

    public static readonly KeybindAction TransformRotate = Keyboard(
        "transform_rotate",
        "Rotate Gizmo",
        Key.R
    );
    public static readonly KeybindAction TransformTranslate = Keyboard(
        "transform_translate",
        "Translate Gizmo",
        Key.T
    );
    public static readonly KeybindAction TransformScale = Keyboard(
        "transform_scale",
        "Scale Gizmo",
        Key.Y
    );

    public static readonly KeybindAction SelectionObject = Keyboard(
        "selection_object",
        "Object Selection Mode",
        Key.Key1
    );
    public static readonly KeybindAction SelectionVertex = Keyboard(
        "selection_vertex",
        "Vertex Selection Mode",
        Key.Key2
    );
    public static readonly KeybindAction SelectionEdge = Keyboard(
        "selection_edge",
        "Edge Selection Mode",
        Key.Key3
    );
    public static readonly KeybindAction SelectionFace = Keyboard(
        "selection_face",
        "Face Selection Mode",
        Key.Key4
    );

    public static readonly KeybindAction MergeVertices = Keyboard(
        "tool_merge_vertices",
        "Merge Vertices",
        Key.M,
        SelectionMode.Vertex
    );
    public static readonly KeybindAction DissolveVertices = Keyboard(
        "tool_dissolve_vertices",
        "Dissolve Vertex",
        Key.X,
        SelectionMode.Vertex
    );
    public static readonly KeybindAction FlipNormals = Keyboard(
        "tool_flip_normals",
        "Flip Normals",
        Key.N,
        SelectionMode.Object
    );
    public static readonly KeybindAction FillFace = Keyboard(
        "tool_fill_face",
        "Fill Face",
        Key.F,
        SelectionMode.Edge
    );
    public static readonly KeybindAction BridgeEdges = Keyboard(
        "tool_bridge_edges",
        "Bridge Edges",
        Key.J,
        SelectionMode.Edge
    );
    public static readonly KeybindAction Bevel = Keyboard(
        "tool_bevel",
        "Bevel",
        Key.B,
        SelectionMode.Edge
    );
    public static readonly KeybindAction CreatePrimitive = Keyboard(
        "tool_create_primitive",
        "Create Primitive",
        Key.P,
        SelectionMode.Object
    );
    public static readonly KeybindAction Transform = Keyboard("tool_transform", "Transform", Key.G);

    public static IReadOnlyList<KeybindAction> All { get; } =
    [
        Save,
        Undo,
        Redo,
        Delete,
        CameraForward,
        CameraBack,
        CameraLeft,
        CameraRight,
        TransformRotate,
        TransformTranslate,
        TransformScale,
        SelectionObject,
        SelectionVertex,
        SelectionEdge,
        SelectionFace,
        MergeVertices,
        DissolveVertices,
        FlipNormals,
        FillFace,
        BridgeEdges,
        Bevel,
        CreatePrimitive,
        Transform,
    ];

    private static KeybindAction Keyboard(
        string id,
        string name,
        Key key,
        SelectionMode modes = EditorTool.AllSelectionModes,
        bool ctrl = false
    ) => new(id, name, new InputEventKey { PhysicalKeycode = key, CtrlPressed = ctrl }, modes);
}
