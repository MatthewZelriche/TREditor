using Godot;

namespace TREditor.GDExtension;

// Describes a box centered at the origin.
public readonly record struct BoxDescription(Vector3 Size);

// Describes a capped cylinder centered at the origin and aligned to the Y axis.
public readonly record struct CylinderDescription(float Radius, float Height, int RadialSegments);
