using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private sealed partial class ConnectedBevel
    {
        private sealed partial class JunctionEdit
        {
            private sealed class TriangleTree
            {
                private static readonly IComparer<BevelTriangle>[] Comparers =
                [
                    ByAxis(0),
                    ByAxis(1),
                    ByAxis(2),
                ];
                private readonly BevelTriangle[] _triangles;
                private readonly Node _root;

                public TriangleTree(BevelTriangle[] triangles)
                {
                    _triangles = triangles;
                    _root = Build(0, triangles.Length);
                }

                public bool HasOverlap() => Overlaps(_root, _root);

                private static IComparer<BevelTriangle> ByAxis(int axis) =>
                    Comparer<BevelTriangle>.Create(
                        (a, b) => a.Center[axis].CompareTo(b.Center[axis])
                    );

                private Node Build(int first, int count)
                {
                    Aabb bounds = _triangles[first].Bounds;
                    for (int index = first + 1; index < first + count; index++)
                    {
                        bounds = bounds.Merge(_triangles[index].Bounds);
                    }
                    if (count <= 8)
                    {
                        return new Node(bounds, first, count);
                    }

                    Array.Sort(
                        _triangles,
                        first,
                        count,
                        Comparers[(int)bounds.Size.MaxAxisIndex()]
                    );
                    int left = count / 2;
                    return new Node(
                        bounds,
                        first,
                        count,
                        Build(first, left),
                        Build(first + left, count - left)
                    );
                }

                private bool Overlaps(Node first, Node second)
                {
                    if (!first.Bounds.Intersects(second.Bounds))
                    {
                        return false;
                    }
                    if (first == second && first.Left is { } left)
                    {
                        Node right = first.Right!;
                        return Overlaps(left, left)
                            || Overlaps(left, right)
                            || Overlaps(right, right);
                    }
                    if (
                        first.Left is not null
                        && (second.Left is null || first.Count >= second.Count)
                    )
                    {
                        return Overlaps(first.Left, second) || Overlaps(first.Right!, second);
                    }
                    if (second.Left is not null)
                    {
                        return Overlaps(first, second.Left) || Overlaps(first, second.Right!);
                    }

                    for (int i = first.First; i < first.First + first.Count; i++)
                    {
                        int start = first == second ? i + 1 : second.First;
                        for (int j = start; j < second.First + second.Count; j++)
                        {
                            BevelTriangle a = _triangles[i];
                            BevelTriangle b = _triangles[j];
                            if (a.Bounds.Intersects(b.Bounds) && a.Overlaps(b))
                            {
                                return true;
                            }
                        }
                    }
                    return false;
                }

                private sealed class Node(
                    Aabb bounds,
                    int first,
                    int count,
                    Node? left = null,
                    Node? right = null
                )
                {
                    public Aabb Bounds { get; } = bounds;
                    public int First { get; } = first;
                    public int Count { get; } = count;
                    public Node? Left { get; } = left;
                    public Node? Right { get; } = right;
                }
            }

            private readonly struct BevelTriangle
            {
                private readonly Vector3 _a;
                private readonly Vector3 _b;
                private readonly Vector3 _c;
                private readonly Vector3 _normal;
                private readonly float _tolerance;
                public Vector3 Center { get; }
                public Aabb Bounds { get; }

                public BevelTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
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

                public bool Overlaps(BevelTriangle other)
                {
                    float tolerance = MathF.Min(_tolerance, other._tolerance);
                    Vector3 distances = new(
                        Distance(other._a),
                        Distance(other._b),
                        Distance(other._c)
                    );
                    if (OnOneSide(distances, tolerance))
                    {
                        return false;
                    }
                    Vector3 reverse = new(
                        other.Distance(_a),
                        other.Distance(_b),
                        other.Distance(_c)
                    );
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
                        && (
                            Crosses(other, reverse, tolerance)
                            || other.Crosses(this, distances, tolerance)
                        );
                }

                private float Distance(Vector3 point) =>
                    ContainsCorner(point) ? 0f : _normal.Dot(point - _a);

                private bool ContainsCorner(Vector3 point) =>
                    point == _a || point == _b || point == _c;

                private static bool OnOneSide(Vector3 distances, float tolerance) =>
                    distances[(int)distances.MinAxisIndex()] > tolerance
                    || distances[(int)distances.MaxAxisIndex()] < -tolerance;

                private bool Crosses(BevelTriangle target, Vector3 distances, float tolerance) =>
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
                        && Inside(
                            Project(a.Lerp(b, da / (da - db))),
                            ProjectEdges(),
                            tolerance,
                            strict: false
                        );
                }

                private bool CoplanarOverlap(BevelTriangle other, float tolerance)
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
        }
    }
}
