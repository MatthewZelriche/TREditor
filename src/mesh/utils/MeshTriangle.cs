using System;
using Godot;

namespace TREditor.Mesh.Utils;

internal readonly struct MeshTriangle
{
    private readonly Vector3 _a;
    private readonly Vector3 _b;
    private readonly Vector3 _c;
    private readonly Vector3 _normal;
    private readonly float _tolerance;
    public Vector3 Center { get; }
    public Aabb Bounds { get; }

    public MeshTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
    {
        _a = a;
        _b = b;
        _c = c;
        _normal = normal;
        Center = (a + b + c) / 3f;
        Vector3 min = a.Min(b).Min(c);
        Vector3 max = a.Max(b).Max(c);
        Vector3 extent = min.Abs().Max(max.Abs()).Max(max - min);
        _tolerance = extent[(int)extent.MaxAxisIndex()] * 0.000001f;
        Bounds = new Aabb(min, max - min).Grow(_tolerance);
    }

    public bool Overlaps(MeshTriangle other)
    {
        float tolerance = MathF.Min(_tolerance, other._tolerance);
        Vector3 distances = new(Distance(other._a), Distance(other._b), Distance(other._c));
        if (OnOneSide(distances, tolerance))
        {
            return false;
        }
        Vector3 reverse = new(other.Distance(_a), other.Distance(_b), other.Distance(_c));
        if (OnOneSide(reverse, tolerance))
        {
            return false;
        }

        bool coplanar =
            distances.Abs().LengthSquared() <= 3f * tolerance * tolerance
            && reverse.Abs().LengthSquared() <= 3f * tolerance * tolerance;
        if (coplanar)
        {
            return CoplanarOverlap(other, tolerance);
        }

        // Noncoplanar triangles sharing an edge meet only along that edge.
        int shared =
            (ContainsCorner(other._a) ? 1 : 0)
            + (ContainsCorner(other._b) ? 1 : 0)
            + (ContainsCorner(other._c) ? 1 : 0);
        return shared < 2
            && (Crosses(other, reverse, tolerance) || other.Crosses(this, distances, tolerance));
    }

    private float Distance(Vector3 point) => ContainsCorner(point) ? 0f : _normal.Dot(point - _a);

    private bool ContainsCorner(Vector3 point) => point == _a || point == _b || point == _c;

    private static bool OnOneSide(Vector3 distances, float tolerance) =>
        distances[(int)distances.MinAxisIndex()] > tolerance
        || distances[(int)distances.MaxAxisIndex()] < -tolerance;

    private bool Crosses(MeshTriangle target, Vector3 distances, float tolerance) =>
        target.HitsSegment(_a, _b, distances.X, distances.Y, tolerance)
        || target.HitsSegment(_b, _c, distances.Y, distances.Z, tolerance)
        || target.HitsSegment(_c, _a, distances.Z, distances.X, tolerance);

    private bool HitsSegment(Vector3 a, Vector3 b, float da, float db, float tolerance)
    {
        bool onA = MathF.Abs(da) <= tolerance;
        bool onB = MathF.Abs(db) <= tolerance;
        if (onA && onB)
        {
            return CutsTriangle((Project(a), Project(b)), ProjectEdges(), tolerance);
        }
        if (onA || onB)
        {
            Vector3 point = onA ? a : b;
            return !ContainsCorner(point)
                && Inside(Project(point), ProjectEdges(), tolerance, strict: true);
        }
        return MathF.Sign(da) != MathF.Sign(db)
            && Inside(Project(a.Lerp(b, da / (da - db))), ProjectEdges(), tolerance, strict: false);
    }

    private bool CoplanarOverlap(MeshTriangle other, float tolerance)
    {
        var a = ProjectEdges();
        var b = (Project(other._a), Project(other._b), Project(other._c));
        return CutsTriangle((a.A, a.B), b, tolerance)
            || CutsTriangle((a.B, a.C), b, tolerance)
            || CutsTriangle((a.C, a.A), b, tolerance)
            || Inside(Project(Center), b, tolerance, strict: true)
            || Inside(Project(other.Center), a, tolerance, strict: true);
    }

    private (Vector2 A, Vector2 B, Vector2 C) ProjectEdges() =>
        (Project(_a), Project(_b), Project(_c));

    private Vector2 Project(Vector3 point) =>
        GeometryMath.ProjectToPlane(
            point - _a,
            _normal.Abs().MaxAxisIndex(),
            ProjectionOrder.OrientationPreserving
        );

    private static bool CutsTriangle(
        (Vector2 Start, Vector2 End) segment,
        (Vector2 A, Vector2 B, Vector2 C) triangle,
        float tolerance
    ) =>
        GeometryMath.SegmentsConflict(segment, (triangle.A, triangle.B), tolerance)
        || GeometryMath.SegmentsConflict(segment, (triangle.B, triangle.C), tolerance)
        || GeometryMath.SegmentsConflict(segment, (triangle.C, triangle.A), tolerance)
        || Inside(segment.Start, triangle, tolerance, strict: true)
        || Inside(segment.End, triangle, tolerance, strict: true);

    private static bool Inside(
        Vector2 point,
        (Vector2 A, Vector2 B, Vector2 C) triangle,
        float tolerance,
        bool strict
    )
    {
        int a = GeometryMath.SideOfLine((triangle.A, triangle.B), point, tolerance);
        int b = GeometryMath.SideOfLine((triangle.B, triangle.C), point, tolerance);
        int c = GeometryMath.SideOfLine((triangle.C, triangle.A), point, tolerance);
        if (strict)
        {
            return a != 0 && a == b && b == c;
        }
        return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);
    }
}
