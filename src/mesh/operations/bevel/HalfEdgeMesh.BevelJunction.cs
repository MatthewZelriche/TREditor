using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private sealed partial class ConnectedBevel
    {
        private readonly SortedDictionary<VertexID, Junction> _junctions = [];
        private readonly Dictionary<HalfEdgeID, double> _stations = [];
        private readonly Dictionary<HalfEdgeID, double> _gapRates = [];
        private readonly Dictionary<HalfEdgeID, Vector2> _gapElbows = [];
        private readonly List<(BevelFace Face, MovingSegment[] Cuts)> _junctionCuts = [];
        private float _firstCollision = float.PositiveInfinity;
        private HalfEdgeMesh Mesh => mesh;

        public void CollectJunctions(HashSet<HalfEdgeID> selected, HashSet<FaceID> faces)
        {
            foreach (VertexID vertex in selected.Select(mesh.GetOrigin).Distinct().Order())
            {
                List<HalfEdgeID> fan = [];
                foreach (HalfEdgeID spoke in mesh.HalfEdges(vertex))
                {
                    fan.Add(spoke);
                }
                int degree = fan.Count(selected.Contains);
                if (degree < 3)
                {
                    continue;
                }

                // Start at the boundary of an open fan, or at the lowest handle in a closed fan.
                int first = fan.FindIndex(spoke => !mesh.GetFace(spoke).IsValid);
                if (first < 0)
                {
                    first = fan.IndexOf(fan.Min());
                }
                HalfEdgeID[] ordered = [.. fan.Skip(first), .. fan.Take(first)];
                _junctions.Add(vertex, new Junction(ordered, degree == fan.Count));
                foreach (HalfEdgeID spoke in ordered)
                {
                    FaceID face = mesh.GetFace(spoke);
                    if (face.IsValid)
                    {
                        faces.Add(face);
                    }
                }
            }
        }

        public bool InitializeJunctions(Basis basis)
        {
            if (_junctions.Count == 0)
            {
                return true;
            }
            foreach ((VertexID vertex, Junction junction) in _junctions)
            {
                foreach (HalfEdgeID spoke in junction.Spokes)
                {
                    Vector3 leg =
                        basis
                        * (
                            mesh.GetVertexPosition(mesh.GetDestination(spoke))
                            - mesh.GetVertexPosition(vertex)
                        );
                    float length = leg.Length();
                    if (!(length > 0f) || !float.IsFinite(length))
                    {
                        return false;
                    }

                    HalfEdgeID twin = mesh._halfEdges.Get(spoke)->Twin;
                    if (_sides.TryGetValue(spoke, out var front))
                    {
                        var back = _sides[twin];
                        Vector3 direction = leg / length;
                        float setback = MathF.Max(
                            1f,
                            MathF.Max(
                                direction.Dot(basis * RailOffset(front.Start)),
                                direction.Dot(basis * RailOffset(back.End))
                            )
                        );
                        _stations.Add(spoke, setback / length);
                    }
                    else
                    {
                        MeshEdge edge = mesh.GetEdge(spoke);
                        double rate = 1d / length;
                        if (_supports.TryGetValue(edge.First, out var cuts))
                        {
                            double nearest = double.PositiveInfinity;
                            foreach (BevelCorner corner in cuts)
                            {
                                if (corner.Original == vertex)
                                {
                                    nearest = Math.Min(nearest, corner.SupportRate);
                                }
                            }
                            if (double.IsFinite(nearest))
                            {
                                rate = nearest;
                            }
                        }
                        _gapRates.Add(spoke, rate);
                    }
                }
            }

            foreach (BevelFace face in _faces)
            {
                List<MovingSegment> cuts = [];
                for (int index = 0; index < face.Corners.Length; index++)
                {
                    BevelCorner corner = face.Corners[index];
                    BevelCorner before = face.Previous(index);
                    BevelCorner after = face.Next(index);
                    MovingPoint anchor = new(corner.Point, corner.Offset);
                    if (corner.Selected)
                    {
                        cuts.Add(new(anchor, new MovingPoint(after.Point, after.Offset)));
                    }
                    if (!_junctions.ContainsKey(corner.Original))
                    {
                        if (corner.Selected && before.Selected)
                        {
                            cuts.Add(new(new MovingPoint(corner.Point, Vector2.Zero), anchor));
                        }
                        continue;
                    }

                    HalfEdgeID incoming = mesh._halfEdges.Get(before.Edge)->Twin;
                    if (corner.Selected || before.Selected)
                    {
                        if (corner.Selected)
                        {
                            cuts.Add(
                                new(
                                    anchor,
                                    new MovingPoint(
                                        corner.Point,
                                        (after.Point - corner.Point) * (float)_stations[corner.Edge]
                                    )
                                )
                            );
                        }
                        if (before.Selected)
                        {
                            cuts.Add(
                                new(
                                    anchor,
                                    new MovingPoint(
                                        corner.Point,
                                        (before.Point - corner.Point) * (float)_stations[incoming]
                                    )
                                )
                            );
                        }
                        if (corner.SupportChord)
                        {
                            Vector2 offset = corner.Selected
                                ? (before.Point - corner.Point) * (float)_gapRates[incoming]
                                : (after.Point - corner.Point) * (float)_gapRates[corner.Edge];
                            cuts.Add(new(anchor, new MovingPoint(corner.Point, offset)));
                        }
                        continue;
                    }

                    Vector2 toNext = after.Point - corner.Point;
                    Vector2 toPrevious = before.Point - corner.Point;
                    MovingPoint outgoing = new(
                        corner.Point,
                        toNext * (float)_gapRates[corner.Edge]
                    );
                    MovingPoint back = new(corner.Point, toPrevious * (float)_gapRates[incoming]);
                    if (GeometryMath.Cross(toNext.Normalized(), toPrevious.Normalized()) > 0.000001)
                    {
                        cuts.Add(new(outgoing, back));
                    }
                    else
                    {
                        // A chord across a reflex corner would leave the original face.
                        if (
                            !GeometryMath.TryMiterOffset(
                                LeftNormal(toNext),
                                LeftNormal(-toPrevious),
                                out Vector2 offset
                            )
                        )
                        {
                            return false;
                        }
                        _gapElbows.Add(corner.Edge, offset);
                        MovingPoint elbow = new(corner.Point, offset);
                        cuts.Add(new(outgoing, elbow));
                        cuts.Add(new(elbow, back));
                    }
                }
                _junctionCuts.Add((face, [.. cuts]));
            }
            // In a concave face a moving rail can cross a notch and later reenter the face.
            // Bound the search at the first contact while every endpoint is still affine in Width.
            foreach ((BevelFace face, MovingSegment[] cuts) in _junctionCuts)
            {
                for (int index = 0; index < cuts.Length; index++)
                {
                    MovingSegment cut = cuts[index];
                    for (int edge = 0; edge < face.Corners.Length; edge++)
                    {
                        MovingSegment boundary = new(
                            new(face.Corners[edge].Point, Vector2.Zero),
                            new(face.Next(edge).Point, Vector2.Zero)
                        );
                        MeasureContact(cut, boundary, face.Extent);
                    }
                    for (int other = 0; other < index; other++)
                    {
                        MeasureContact(cut, cuts[other], face.Extent);
                    }
                }
            }
            WidthBound = MathF.Min(WidthBound, _firstCollision);
            return true;
        }

        private void MeasureContact(MovingSegment a, MovingSegment b, float extent)
        {
            MeasurePointContact(a.Start, b);
            MeasurePointContact(a.End, b);
            MeasurePointContact(b.Start, a);
            MeasurePointContact(b.End, a);

            void MeasurePointContact(MovingPoint point, MovingSegment segment)
            {
                if (point == segment.Start || point == segment.End)
                {
                    return;
                }
                Vector2 d = segment.End.Origin - segment.Start.Origin;
                Vector2 e = segment.End.Offset - segment.Start.Offset;
                Vector2 u = point.Origin - segment.Start.Origin;
                Vector2 v = point.Offset - segment.Start.Offset;
                double quadratic = GeometryMath.Cross(e, v);
                double linear = GeometryMath.Cross(e, u) + GeometryMath.Cross(d, v);
                double constant = GeometryMath.Cross(d, u);
                if (quadratic == 0d)
                {
                    if (linear != 0d)
                    {
                        CheckRoot(-constant / linear);
                    }
                    else if (constant == 0d)
                    {
                        // Collinear cuts first meet when two of their endpoints coincide.
                        CheckCoincidence(segment.Start);
                        CheckCoincidence(segment.End);
                    }
                    return;
                }
                double discriminant = linear * linear - 4d * quadratic * constant;
                if (discriminant < 0d)
                {
                    return;
                }
                double q = -0.5d * (linear + Math.CopySign(Math.Sqrt(discriminant), linear));
                if (q != 0d)
                {
                    CheckRoot(q / quadratic);
                    CheckRoot(constant / q);
                }

                void CheckCoincidence(MovingPoint endpoint)
                {
                    Vector2 change = point.Offset - endpoint.Offset;
                    if (change == Vector2.Zero)
                    {
                        return;
                    }
                    Vector2 delta = endpoint.Origin - point.Origin;
                    int axis = MathF.Abs(change.X) >= MathF.Abs(change.Y) ? 0 : 1;
                    float root = delta[axis] / change[axis];
                    if ((delta - change * root).Length() <= extent * 0.0000005f)
                    {
                        CheckRoot(root);
                    }
                }

                void CheckRoot(double root)
                {
                    float width = (float)root;
                    if (
                        !(
                            width > extent * 0.0000001f
                            && width <= WidthBound
                            && width < _firstCollision
                        )
                    )
                    {
                        return;
                    }
                    var (start, end) = segment.At(width);
                    Vector2 delta = end - start;
                    float tolerance = extent * 0.0000005f;
                    Vector2 p = point.At(width);
                    if (delta.LengthSquared() <= tolerance * tolerance)
                    {
                        if (p.DistanceTo(start) <= tolerance)
                        {
                            _firstCollision = width;
                        }
                    }
                    else if (
                        (p - start).Dot(delta) >= -tolerance * delta.Length()
                        && (end - p).Dot(delta) >= -tolerance * delta.Length()
                    )
                    {
                        _firstCollision = width;
                    }
                }
            }
        }

        private Vector3 RailOffset(BevelCorner corner)
        {
            if (!corner.Support.IsValid)
            {
                return corner.LocalOffset;
            }
            MeshEdge edge = mesh.GetEdge(corner.Support);
            var (start, end) = mesh.GetVertices(edge);
            Vector3 delta = mesh.GetVertexPosition(end) - mesh.GetVertexPosition(start);
            return delta * (float)(corner.SupportStart ? corner.SupportRate : -corner.SupportRate);
        }

        private bool JunctionsFit(float width)
        {
            if (width >= _firstCollision)
            {
                return false;
            }
            foreach ((HalfEdgeID spoke, double rate) in _stations)
            {
                HalfEdgeID twin = mesh._halfEdges.Get(spoke)->Twin;
                if ((rate + _stations.GetValueOrDefault(twin)) * width >= 0.999999d)
                {
                    return false;
                }
            }
            foreach ((HalfEdgeID spoke, double rate) in _gapRates)
            {
                HalfEdgeID twin = mesh._halfEdges.Get(spoke)->Twin;
                double opposite = _gapRates.GetValueOrDefault(twin);
                MeshEdge edge = mesh.GetEdge(spoke);
                if (_supports.TryGetValue(edge.First, out var cuts))
                {
                    foreach (BevelCorner cut in cuts)
                    {
                        if (cut.Original != mesh.GetOrigin(spoke))
                        {
                            opposite = Math.Max(opposite, cut.SupportRate);
                        }
                    }
                }
                if ((rate + opposite) * width >= 0.999999d)
                {
                    return false;
                }
            }

            foreach ((BevelFace face, MovingSegment[] cuts) in _junctionCuts)
            {
                float tolerance = MathF.Max(0.0000001f, MathF.Max(width, face.Extent) * 0.0000005f);
                for (int index = 0; index < cuts.Length; index++)
                {
                    var cut = cuts[index].At(width);
                    Vector2 original = cuts[index].End.Origin - cuts[index].Start.Origin;
                    if (
                        (
                            original != Vector2.Zero
                            && (cut.End - cut.Start).Dot(original.Normalized()) <= tolerance
                        )
                        || cut.Start.DistanceTo(cut.End) <= tolerance
                        || !face.ContainsPoint(cut.Start.Lerp(cut.End, 0.5f))
                    )
                    {
                        return false;
                    }
                    for (int edge = 0; edge < face.Corners.Length; edge++)
                    {
                        var boundary = (face.Corners[edge].Point, face.Next(edge).Point);
                        // A cut may end on the original boundary, but cannot pass through it.
                        int startSide = GeometryMath.SideOfLine(cut, boundary.Item1, tolerance);
                        if (
                            startSide * GeometryMath.SideOfLine(cut, boundary.Item2, tolerance) < 0
                                && GeometryMath.SideOfLine(boundary, cut.Start, tolerance)
                                    * GeometryMath.SideOfLine(boundary, cut.End, tolerance)
                                    < 0
                            || startSide == 0
                                && GeometryMath.ProjectsInsideSegment(
                                    cut,
                                    boundary.Item1,
                                    tolerance
                                )
                        )
                        {
                            return false;
                        }
                    }
                    for (int previous = 0; previous < index; previous++)
                    {
                        if (GeometryMath.SegmentsConflict(cut, cuts[previous].At(width), tolerance))
                        {
                            return false;
                        }
                    }
                }
            }
            return true;
        }

        private string? ApplyJunctions(BevelOptions options)
        {
            JunctionEdit edit = new(this, options);
            if (!edit.Build())
            {
                return "The junction would fold, overlap, or collapse. Adjust Width or Shape.";
            }
            edit.Write();
            return null;
        }

        private sealed record Junction(HalfEdgeID[] Spokes, bool FullySelected);

        private readonly record struct MovingPoint(Vector2 Origin, Vector2 Offset)
        {
            public Vector2 At(float width) => Origin + Offset * width;
        }

        private readonly record struct MovingSegment(MovingPoint Start, MovingPoint End)
        {
            public (Vector2 Start, Vector2 End) At(float width) => (Start.At(width), End.At(width));
        }
    }
}
