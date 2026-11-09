using Godot;
using TREditor.Mesh;

public enum PrimitiveKind
{
    Box,
    Cylinder,
}

public readonly record struct PrimitiveToolOptions(
    PrimitiveKind Primitive,
    BoxDescription Box,
    CylinderDescription Cylinder
)
{
    public static PrimitiveToolOptions Default =>
        new(
            PrimitiveKind.Box,
            new BoxDescription(Vector3.One),
            new CylinderDescription(1, 2, 16)
        );
}
