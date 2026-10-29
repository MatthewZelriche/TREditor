using Godot;

namespace TREditor.Mesh.Utils;

internal enum ProjectionOrder
{
    OrientationPreserving,
    CoordinateAscending,
}

internal static class GeometryMath
{
    // Adds one polygon edge's contribution to a Newell's method normal.
    public static void AccumulateNewellNormal(ref Vector3 normal, Vector3 current, Vector3 next)
    {
        normal.X += (current.Y - next.Y) * (current.Z + next.Z);
        normal.Y += (current.Z - next.Z) * (current.X + next.X);
        normal.Z += (current.X - next.X) * (current.Y + next.Y);
    }

    // OrientationPreserving keeps the projected winding consistent with the dropped axis's
    // positive direction; CoordinateAscending always keeps the remaining axes in X, Y, Z order.
    public static Vector2 ProjectToPlane(
        Vector3 vector,
        Vector3.Axis droppedAxis,
        ProjectionOrder order
    )
    {
        return droppedAxis switch
        {
            Vector3.Axis.X => new Vector2(vector.Y, vector.Z),
            Vector3.Axis.Y => order == ProjectionOrder.OrientationPreserving
                ? new Vector2(vector.Z, vector.X)
                : new Vector2(vector.X, vector.Z),
            Vector3.Axis.Z => new Vector2(vector.X, vector.Y),
            _ => default,
        };
    }

    // Products of two floats are exact in double, so these stay precise for near-degenerate input.
    public static double Cross(Vector2 a, Vector2 b)
    {
        return ((double)a.X * b.Y) - ((double)b.X * a.Y);
    }

    public static double Cross(Vector2 a, Vector2 b, Vector2 c)
    {
        return ((double)(b.X - a.X) * (c.Y - a.Y)) - ((double)(b.Y - a.Y) * (c.X - a.X));
    }

    public static bool PointInTriangle(
        Vector2 point,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        double orientation,
        double epsilon
    )
    {
        return Cross(a, b, point) * orientation >= -epsilon
            && Cross(b, c, point) * orientation >= -epsilon
            && Cross(c, a, point) * orientation >= -epsilon;
    }
}
