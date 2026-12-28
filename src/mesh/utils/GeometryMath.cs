using System;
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

    // Computes the displacement of a corner when both incident lines are offset by one unit.
    // The normals must be unit length.
    public static bool TryMiterOffset(Vector2 firstNormal, Vector2 secondNormal, out Vector2 offset)
    {
        float denominator = 1f + firstNormal.Dot(secondNormal);
        if (denominator <= 0.000001f || firstNormal == Vector2.Zero || secondNormal == Vector2.Zero)
        {
            offset = Vector2.Zero;
            return false;
        }

        offset = (firstNormal + secondNormal) / denominator;
        return true;
    }

    // Detects crossings and endpoint-to-interior contact. Shared endpoints alone are allowed.
    public static bool SegmentsConflict(
        (Vector2 Start, Vector2 End) first,
        (Vector2 Start, Vector2 End) second,
        float tolerance
    )
    {
        int a = SideOfLine(first, second.Start, tolerance);
        int b = SideOfLine(first, second.End, tolerance);
        int c = SideOfLine(second, first.Start, tolerance);
        int d = SideOfLine(second, first.End, tolerance);
        return (a * b < 0 && c * d < 0)
            || (a == 0 && ProjectsInsideSegment(first, second.Start, tolerance))
            || (b == 0 && ProjectsInsideSegment(first, second.End, tolerance))
            || (c == 0 && ProjectsInsideSegment(second, first.Start, tolerance))
            || (d == 0 && ProjectsInsideSegment(second, first.End, tolerance));
    }

    // Returns the side of a directed line using a perpendicular distance tolerance.
    public static int SideOfLine((Vector2 Start, Vector2 End) line, Vector2 point, float tolerance)
    {
        double cross = Cross(line.Start, line.End, point);
        double areaTolerance = line.Start.DistanceTo(line.End) * tolerance;
        return Math.Abs(cross) <= areaTolerance ? 0 : Math.Sign(cross);
    }

    // Tests the projection along the segment. Use SideOfLine to check collinearity.
    public static bool ProjectsInsideSegment(
        (Vector2 Start, Vector2 End) segment,
        Vector2 point,
        float tolerance
    )
    {
        Vector2 direction = segment.End - segment.Start;
        float length = direction.Length();
        return (point - segment.Start).Dot(direction) > tolerance * length
            && (segment.End - point).Dot(direction) > tolerance * length;
    }

    public static bool HasPositiveArea(
        Vector2 a,
        Vector2 b,
        Vector2 c,
        double orientation,
        double epsilon
    )
    {
        // Use the two shortest sides so a long thin but well-defined triangle survives.
        double ab = a.DistanceSquaredTo(b);
        double bc = b.DistanceSquaredTo(c);
        double ca = c.DistanceSquaredTo(a);
        double roundoff = 0.000002d * Math.Sqrt(Math.Min(ab * bc, Math.Min(bc * ca, ca * ab)));
        return Cross(a, b, c) * orientation > Math.Max(epsilon, roundoff);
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
