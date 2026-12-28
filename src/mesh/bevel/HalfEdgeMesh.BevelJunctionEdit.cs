using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private sealed partial class ConnectedBevel
    {
        private sealed partial class JunctionEdit(ConnectedBevel geometry, BevelOptions options)
        {
            private HalfEdgeMesh Mesh => geometry.Mesh;
            private int Steps => options.Steps;
            private float Width => options.Width;
            private readonly Dictionary<VertexID, PlannedVertex> _originals = [];
            private readonly SortedDictionary<HalfEdgeID, List<Cut>> _supports = [];
            private readonly Dictionary<BevelCorner, Sample[]> _rails = [];
            private readonly Dictionary<(HalfEdgeID Edge, bool Start), Sample[]> _ends = [];
            private readonly Dictionary<HalfEdgeID, PlannedVertex[]> _spokes = [];
            private readonly List<PlannedVertex> _vertices = [];
            private readonly List<PlannedFace> _faces = [];
            private readonly Dictionary<HalfEdgeID, DirectedEdge> _selected = [];
            private readonly Dictionary<PlannedVertex, (Positions Sum, int Count)> _profiles = [];
            private readonly HashSet<PlannedVertex> _anchors = [];

            public bool Build()
            {
                PlanSupportCuts();
                foreach (BevelFace face in geometry._faces)
                {
                    foreach (BevelCorner corner in face.Corners)
                    {
                        if (corner.Offset != Vector2.Zero)
                        {
                            PlanRails(corner);
                        }
                    }
                }
                foreach (HalfEdgeID side in geometry._sides.Keys.Order())
                {
                    HalfEdgeID twin = Mesh._halfEdges.Get(side)->Twin;
                    if (side.CompareTo(twin) < 0)
                    {
                        PlanStripEnds(side, twin, true);
                        PlanStripEnds(side, twin, false);
                        _selected.Add(
                            side,
                            new(_ends[(side, true)][0].Vertex, _ends[(side, false)][0].Vertex)
                        );
                    }
                }
                foreach ((PlannedVertex vertex, var profile) in _profiles)
                {
                    if (!_anchors.Contains(vertex))
                    {
                        vertex.Positions = profile.Sum.Scale(1f / profile.Count);
                    }
                }
                foreach ((VertexID vertex, Junction junction) in geometry._junctions)
                {
                    PlanSpokes(Original(vertex), junction);
                }
                foreach (BevelFace face in geometry._faces)
                {
                    PlanFace(face);
                }
                return Validate();
            }

            private PlannedVertex NewVertex(Positions positions)
            {
                PlannedVertex vertex = new(positions);
                _vertices.Add(vertex);
                return vertex;
            }

            private PlannedVertex Original(VertexID id)
            {
                if (!_originals.TryGetValue(id, out var vertex))
                {
                    vertex = new(new Positions(Mesh.GetVertexPosition(id))) { Id = id };
                    _originals.Add(id, vertex);
                }
                return vertex;
            }

            private void PlanSupportCuts()
            {
                foreach ((HalfEdgeID edge, var corners) in geometry._supports)
                {
                    foreach (BevelCorner corner in corners)
                    {
                        int first = geometry._junctions.ContainsKey(corner.Original) ? Steps : 1;
                        for (int step = first; step <= Steps; step++)
                        {
                            Add(edge, SupportFraction(corner, step));
                        }
                    }
                }
                foreach ((HalfEdgeID spoke, double rate) in geometry._gapRates)
                {
                    HalfEdgeID edge = Mesh.GetEdge(spoke).First;
                    Add(edge, spoke == edge ? rate * Width : 1d - rate * Width);
                }
                foreach ((HalfEdgeID edge, List<Cut> cuts) in _supports)
                {
                    cuts.Sort(static (a, b) => a.Fraction.CompareTo(b.Fraction));
                    Vector3 a = Original(Mesh.GetOrigin(edge)).Positions.Sharp;
                    Vector3 b = Original(Mesh.GetDestination(edge)).Positions.Sharp;
                    int unique = 0;
                    foreach (Cut cut in cuts.ToArray())
                    {
                        double tolerance = CutTolerance(cut.Fraction);
                        if (unique == 0 || cut.Fraction - cuts[unique - 1].Fraction > tolerance)
                        {
                            cuts[unique++] = cut with
                            {
                                Vertex = NewVertex(new Positions(a.Lerp(b, (float)cut.Fraction))),
                            };
                        }
                    }
                    cuts.RemoveRange(unique, cuts.Count - unique);
                }

                void Add(HalfEdgeID edge, double fraction)
                {
                    if (!_supports.TryGetValue(edge, out var cuts))
                    {
                        cuts = [];
                        _supports.Add(edge, cuts);
                    }
                    cuts.Add(new(fraction, null!));
                }
            }

            private double SupportFraction(BevelCorner corner, int step)
            {
                double fraction = corner.SupportRate * Width * step / Steps;
                return corner.SupportStart ? fraction : 1d - fraction;
            }

            private static double CutTolerance(double fraction) =>
                0.000001d * Math.Min(fraction, 1d - fraction);

            private Cut FindCut(HalfEdgeID edge, double fraction)
            {
                foreach (Cut cut in _supports[edge])
                {
                    if (Math.Abs(cut.Fraction - fraction) <= CutTolerance(fraction))
                    {
                        return cut;
                    }
                }
                throw new UnreachableException();
            }

            private void PlanRails(BevelCorner corner)
            {
                Sample[] rails = new Sample[Steps + 1];
                rails[0] = new(Original(corner.Original), corner.UV);
                int first = geometry._junctions.ContainsKey(corner.Original) ? Steps : 1;
                for (int step = first; step <= Steps; step++)
                {
                    if (corner.Support.IsValid)
                    {
                        Cut cut = FindCut(corner.Support, SupportFraction(corner, step));
                        HalfEdgeID incoming = Mesh._halfEdges.Get(corner.Edge)->Previous;
                        HalfEdgeID support =
                            Mesh.GetEdge(corner.Edge).First == corner.Support
                                ? corner.Edge
                                : incoming;
                        rails[step] = new(cut.Vertex, BoundaryUv(support, cut.Fraction));
                    }
                    else
                    {
                        float distance = Width * step / Steps;
                        Vector3 position =
                            rails[0].Vertex.Positions.Sharp + corner.LocalOffset * distance;
                        rails[step] = new(
                            NewVertex(new Positions(position)),
                            corner.UV + corner.UvOffset * distance
                        );
                    }
                }
                _rails.Add(corner, rails);
                _anchors.Add(rails[Steps].Vertex);
            }

            private Vector2 BoundaryUv(HalfEdgeID edge, double fraction)
            {
                HalfEdge data = *Mesh._halfEdges.Get(edge);
                float t = (float)(edge.CompareTo(data.Twin) < 0 ? fraction : 1d - fraction);
                return data.UV.Lerp(Mesh._halfEdges.Get(data.Next)->UV, t);
            }

            private Sample Rail(BevelCorner corner, int step) =>
                _rails.TryGetValue(corner, out var rails)
                    ? rails[step]
                    : new(Original(corner.Original), corner.UV);

            private void PlanStripEnds(HalfEdgeID side, HalfEdgeID twin, bool start)
            {
                var front = geometry._sides[side];
                var back = geometry._sides[twin];
                BevelCorner left = start ? front.Start : front.End;
                BevelCorner right = start ? back.End : back.Start;
                Sample[] first;
                Sample[] second;
                HalfEdgeID spoke = start ? side : twin;
                if (geometry._stations.TryGetValue(spoke, out double rate))
                {
                    float fraction = (float)(rate * Width);
                    Vector3 crease = Mesh.GetVertexPosition(left.Original)
                        .Lerp(Mesh.GetVertexPosition(Mesh.GetDestination(spoke)), fraction);
                    Vector2 leftUv = left.UV.Lerp((start ? front.End : front.Start).UV, fraction);
                    Vector2 rightUv = right.UV.Lerp((start ? back.Start : back.End).UV, fraction);
                    first = new Sample[Steps + 1];
                    second = new Sample[Steps + 1];
                    first[Steps] = Rail(left, Steps);
                    second[Steps] = Rail(right, Steps);
                    Vector3 a = first[Steps].Vertex.Positions.Sharp;
                    Vector3 b = second[Steps].Vertex.Positions.Sharp;
                    PlannedVertex station = NewVertex(Profile(a, crease, b, crease, 0.5f));
                    first[0] = new(station, leftUv);
                    second[0] = new(station, rightUv);
                    for (int step = 1; step < Steps; step++)
                    {
                        float u = (float)step / Steps;
                        first[step] = new(
                            NewVertex(Profile(a, crease, b, crease.Lerp(a, u), (1f - u) * 0.5f)),
                            leftUv.Lerp(first[Steps].UV, u)
                        );
                        second[step] = new(
                            NewVertex(Profile(a, crease, b, crease.Lerp(b, u), (1f + u) * 0.5f)),
                            rightUv.Lerp(second[Steps].UV, u)
                        );
                    }
                }
                else
                {
                    first = _rails[left];
                    second = _rails[right];
                    Vector3 crease = first[0].Vertex.Positions.Sharp;
                    Vector3 a = first[Steps].Vertex.Positions.Sharp;
                    Vector3 b = second[Steps].Vertex.Positions.Sharp;
                    for (int step = 0; step < Steps; step++)
                    {
                        float u = (float)step / Steps;
                        Accumulate(first[step].Vertex, (1f - u) * 0.5f);
                        if (step != 0)
                        {
                            Accumulate(second[step].Vertex, (1f + u) * 0.5f);
                        }
                    }

                    void Accumulate(PlannedVertex vertex, float t)
                    {
                        var (sum, count) = _profiles.GetValueOrDefault(vertex);
                        _profiles[vertex] = (
                            sum.Add(Profile(a, crease, b, vertex.Positions.Sharp, t)),
                            count + 1
                        );
                    }
                }
                _ends.Add((side, start), first);
                _ends.Add((twin, !start), second);
            }

            private static Positions Profile(
                Vector3 a,
                Vector3 crease,
                Vector3 b,
                Vector3 sharp,
                float t
            ) =>
                new(
                    sharp,
                    EvaluateBevelProfile(a, crease, b, sharp, t, 0.5f),
                    EvaluateBevelProfile(a, crease, b, sharp, t, 0f)
                );

            private void PlanSpokes(PlannedVertex center, Junction junction)
            {
                if (junction.FullySelected)
                {
                    Vector3 sharp = center.Positions.Sharp;
                    Vector3 displacement = Vector3.Zero;
                    foreach (HalfEdgeID spoke in junction.Spokes)
                    {
                        displacement += _ends[(spoke, true)][Steps].Vertex.Positions.Sharp - sharp;
                    }
                    Vector3 flat = sharp + displacement / junction.Spokes.Length;
                    center.Positions = new(sharp, sharp.Lerp(flat, 0.5f), flat);
                }
                foreach (HalfEdgeID spoke in junction.Spokes)
                {
                    if (!_ends.TryGetValue((spoke, true), out Sample[]? end))
                    {
                        continue;
                    }
                    PlannedVertex[] samples = new PlannedVertex[Steps + 1];
                    samples[0] = center;
                    samples[Steps] = end[0].Vertex;
                    for (int step = 1; step < Steps; step++)
                    {
                        samples[step] = NewVertex(
                            center.Positions.Lerp(samples[Steps].Positions, (float)step / Steps)
                        );
                    }
                    _spokes.Add(spoke, samples);
                }
            }

            private void PlanFace(BevelFace face)
            {
                Sample[] incoming = new Sample[face.Corners.Length];
                Sample[] outgoing = new Sample[face.Corners.Length];
                Sample?[] elbows = new Sample?[face.Corners.Length];
                for (int index = 0; index < face.Corners.Length; index++)
                {
                    BevelCorner corner = face.Corners[index];
                    BevelCorner before = face.Previous(index);
                    BevelCorner after = face.Next(index);
                    if (corner.SupportChord)
                    {
                        incoming[index] = before.Selected
                            ? Rail(corner, Steps)
                            : GapSample(before.Edge, atStart: false);
                        outgoing[index] = corner.Selected
                            ? Rail(corner, Steps)
                            : GapSample(corner.Edge, atStart: true);
                    }
                    else if (
                        !geometry._junctions.ContainsKey(corner.Original)
                        || corner.Selected
                        || before.Selected
                    )
                    {
                        incoming[index] = outgoing[index] = Rail(corner, Steps);
                    }
                    else
                    {
                        incoming[index] = GapSample(before.Edge, atStart: false);
                        outgoing[index] = GapSample(corner.Edge, atStart: true);
                        if (geometry._gapElbows.TryGetValue(corner.Edge, out Vector2 offset))
                        {
                            var uvOffset = MeasureMiterUv(
                                face.Corners,
                                corner,
                                before,
                                after,
                                offset
                            );
                            var position =
                                Original(corner.Original).Positions.Sharp
                                + face.LocalOffset(offset * Width);
                            elbows[index] = new Sample(
                                NewVertex(new Positions(position)),
                                corner.UV + uvOffset * Width
                            );
                        }
                    }

                    if (corner.Selected)
                    {
                        PlanBands(face.Id, corner.Edge, corner, after, before.Edge);
                    }
                    if (geometry._junctions.ContainsKey(corner.Original))
                    {
                        PlanSector(
                            face.Id,
                            corner,
                            before,
                            incoming[index],
                            outgoing[index],
                            elbows[index]
                        );
                    }
                }

                List<Sample> loop = [];
                for (int index = 0; index < face.Corners.Length; index++)
                {
                    BevelCorner corner = face.Corners[index];
                    if (incoming[index].Vertex != outgoing[index].Vertex)
                    {
                        loop.Add(incoming[index]);
                        if (elbows[index] is { } elbow)
                        {
                            loop.Add(elbow);
                        }
                    }
                    loop.Add(outgoing[index]);
                    if (!corner.Selected)
                    {
                        int next = (index + 1) % face.Corners.Length;
                        AppendCuts(
                            loop,
                            corner.Edge,
                            outgoing[index].Vertex,
                            incoming[next].Vertex
                        );
                    }
                }
                _faces.Add(new(face.Id, [.. loop], ReuseSource: true));
            }

            private Sample GapSample(HalfEdgeID side, bool atStart)
            {
                HalfEdgeID spoke = atStart ? side : Mesh._halfEdges.Get(side)->Twin;
                HalfEdgeID edge = Mesh.GetEdge(side).First;
                double fraction = geometry._gapRates[spoke] * Width;
                Cut cut = FindCut(edge, spoke == edge ? fraction : 1d - fraction);
                return new(cut.Vertex, BoundaryUv(side, cut.Fraction));
            }

            private void PlanBands(
                FaceID source,
                HalfEdgeID side,
                BevelCorner start,
                BevelCorner end,
                HalfEdgeID before
            )
            {
                Sample[] first = _ends[(side, true)];
                Sample[] last = _ends[(side, false)];
                for (int step = 1; step <= Steps; step++)
                {
                    List<Sample> loop = [first[step - 1], last[step - 1]];
                    if (end.Support.IsValid && !geometry._junctions.ContainsKey(end.Original))
                    {
                        AppendCuts(loop, end.Edge, last[step - 1].Vertex, last[step].Vertex);
                    }
                    loop.Add(last[step]);
                    loop.Add(first[step]);
                    if (start.Support.IsValid && !geometry._junctions.ContainsKey(start.Original))
                    {
                        AppendCuts(loop, before, first[step].Vertex, first[step - 1].Vertex);
                    }
                    _faces.Add(new(source, [.. loop]));
                }
            }

            private void AppendCuts(
                List<Sample> loop,
                HalfEdgeID side,
                PlannedVertex from,
                PlannedVertex to
            )
            {
                HalfEdgeID edge = Mesh.GetEdge(side).First;
                if (!_supports.TryGetValue(edge, out var cuts))
                {
                    return;
                }
                double fromFraction = Fraction(from);
                double toFraction = Fraction(to);
                // The caller supplies the winding, which can oppose the face half-edge.
                int index = fromFraction < toFraction ? 0 : cuts.Count - 1;
                int step = fromFraction < toFraction ? 1 : -1;
                for (; index >= 0 && index < cuts.Count; index += step)
                {
                    Cut cut = cuts[index];
                    if (
                        cut.Fraction > Math.Min(fromFraction, toFraction)
                        && cut.Fraction < Math.Max(fromFraction, toFraction)
                    )
                    {
                        loop.Add(new(cut.Vertex, BoundaryUv(side, cut.Fraction)));
                    }
                }

                double Fraction(PlannedVertex vertex)
                {
                    if (vertex.Id == Mesh.GetOrigin(edge))
                    {
                        return 0d;
                    }
                    if (vertex.Id == Mesh.GetDestination(edge))
                    {
                        return 1d;
                    }
                    return cuts.Find(cut => cut.Vertex == vertex).Fraction;
                }
            }

            private void PlanSector(
                FaceID source,
                BevelCorner corner,
                BevelCorner before,
                Sample incoming,
                Sample outgoing,
                Sample? elbow
            )
            {
                HalfEdgeID incomingSpoke = Mesh._halfEdges.Get(before.Edge)->Twin;
                Sample center = new(Original(corner.Original), corner.UV);
                Sample[] outPath = SectorPath(corner.Edge, true, center, outgoing);
                Sample[] inPath = SectorPath(before.Edge, false, center, incoming);
                if (corner.SupportChord)
                {
                    if (corner.Selected)
                    {
                        Sample[] end = _ends[(corner.Edge, true)];
                        FillTriangle(
                            source,
                            [.. outPath, .. end.Skip(1)],
                            center,
                            outPath[^1],
                            outgoing
                        );
                        FillTriangle(
                            source,
                            [center, outgoing, .. inPath.Reverse().SkipLast(1)],
                            center,
                            outgoing,
                            incoming
                        );
                    }
                    else
                    {
                        Sample[] end = _ends[(before.Edge, false)];
                        FillTriangle(source, [.. outPath, incoming], center, outgoing, incoming);
                        FillTriangle(
                            source,
                            [center, .. end.Reverse(), .. inPath.Reverse().Skip(1).SkipLast(1)],
                            center,
                            incoming,
                            inPath[^1]
                        );
                    }
                    return;
                }
                if (corner.Selected && before.Selected)
                {
                    Sample[] a = _ends[(corner.Edge, true)];
                    Sample[] b = _ends[(before.Edge, false)];
                    Vector3 origin = center.Vertex.Positions.Sharp;
                    Vector3 x = outPath[^1].Vertex.Positions.Sharp - origin;
                    Vector3 y = inPath[^1].Vertex.Positions.Sharp - origin;
                    Vector3 diagonal = outgoing.Vertex.Positions.Sharp - origin;
                    if (
                        x.Cross(diagonal).Dot(diagonal.Cross(y)) > 0f
                        && x.Cross(y).Dot(x.Cross(diagonal)) > 0f
                        && PlanGrid(source, outPath, inPath, a, b)
                    )
                    {
                        return;
                    }

                    // Split a reflex or warped sector along its face-local miter.
                    FillTriangle(source, [.. outPath, .. a.Skip(1)], center, outPath[^1], outgoing);
                    FillTriangle(
                        source,
                        [
                            center,
                            incoming,
                            .. b.Reverse().Skip(1),
                            .. inPath.Reverse().Skip(1).SkipLast(1),
                        ],
                        center,
                        incoming,
                        inPath[^1]
                    );
                    return;
                }

                List<Sample> boundary = [.. outPath];
                if (corner.Selected)
                {
                    boundary.AddRange(_ends[(corner.Edge, true)].Skip(1));
                }
                if (elbow is { } bend)
                {
                    FillTriangle(source, [.. boundary, bend], center, outgoing, bend);
                    FillTriangle(
                        source,
                        [center, bend, .. inPath.Reverse().SkipLast(1)],
                        center,
                        bend,
                        incoming
                    );
                    return;
                }
                if (before.Selected)
                {
                    boundary.AddRange(
                        _ends[(before.Edge, false)]
                            .Reverse()
                            .Skip(incoming.Vertex == outgoing.Vertex ? 1 : 0)
                    );
                    boundary.AddRange(inPath.Reverse().Skip(1).SkipLast(1));
                }
                else
                {
                    boundary.AddRange(
                        inPath
                            .Reverse()
                            .Skip(incoming.Vertex == outgoing.Vertex ? 1 : 0)
                            .SkipLast(1)
                    );
                }
                FillTriangle(source, boundary, center, outPath[^1], inPath[^1]);

                Sample[] SectorPath(HalfEdgeID side, bool start, Sample origin, Sample anchor)
                {
                    HalfEdgeID spoke = start ? side : incomingSpoke;
                    if (_spokes.TryGetValue(spoke, out var vertices))
                    {
                        Sample terminal = _ends[(side, start)][0];
                        return vertices
                            .Select(
                                (vertex, index) =>
                                    new Sample(
                                        vertex,
                                        origin.UV.Lerp(terminal.UV, (float)index / Steps)
                                    )
                            )
                            .ToArray();
                    }

                    List<Sample> samples = [origin];
                    AppendCuts(samples, side, origin.Vertex, anchor.Vertex);
                    samples.Add(anchor);
                    return [.. samples];
                }
            }

            private void FillTriangle(
                FaceID source,
                IEnumerable<Sample> samples,
                Sample a,
                Sample b,
                Sample c
            )
            {
                Sample[] boundary = [.. samples];
                Positions centroid = a
                    .Vertex.Positions.Lerp(b.Vertex.Positions, 0.5f)
                    .Lerp(c.Vertex.Positions, 1f / 3f);
                // The center is the only free vertex in this triangular fill. Weight the
                // pinned displacements by boundary length so Steps does not bias the solve.
                Vector3 correction = Vector3.Zero;
                float perimeter = 0f;
                for (int index = 0; index < boundary.Length; index++)
                {
                    Positions p = boundary[index].Vertex.Positions;
                    Positions q = boundary[(index + 1) % boundary.Length].Vertex.Positions;
                    float length = p.Sharp.DistanceTo(q.Sharp);
                    correction += (Residual(p) + Residual(q)) * (0.5f * length);
                    perimeter += length;
                }
                centroid = centroid with
                {
                    Rounded = centroid.Flat.Lerp(centroid.Sharp, 0.5f) + correction / perimeter,
                };
                Sample center = new(NewVertex(centroid), (a.UV + b.UV + c.UV) / 3f);
                for (int index = 0; index < boundary.Length; index++)
                {
                    _faces.Add(
                        new(
                            source,
                            [center, boundary[index], boundary[(index + 1) % boundary.Length]]
                        )
                    );
                }

                static Vector3 Residual(Positions p) => p.Rounded - p.Flat.Lerp(p.Sharp, 0.5f);
            }

            private bool PlanGrid(
                FaceID source,
                Sample[] x,
                Sample[] y,
                Sample[] right,
                Sample[] top
            )
            {
                Sample[,] grid = new Sample[Steps + 1, Steps + 1];
                for (int step = 0; step <= Steps; step++)
                {
                    grid[step, 0] = x[step];
                    grid[0, step] = y[step];
                    grid[Steps, step] = right[step];
                    grid[step, Steps] = top[step];
                }

                List<PlannedVertex> interior = [];
                for (int row = 1; row < Steps; row++)
                {
                    for (int col = 1; col < Steps; col++)
                    {
                        float u = (float)col / Steps;
                        float v = (float)row / Steps;
                        Positions p = Coons(
                            x[col].Vertex.Positions,
                            y[row].Vertex.Positions,
                            right[row].Vertex.Positions,
                            top[col].Vertex.Positions,
                            u,
                            v,
                            grid[0, 0].Vertex.Positions,
                            grid[Steps, 0].Vertex.Positions,
                            grid[0, Steps].Vertex.Positions,
                            grid[Steps, Steps].Vertex.Positions
                        );
                        Vector2 uv =
                            x[col].UV.Lerp(top[col].UV, v)
                            + y[row].UV.Lerp(right[row].UV, u)
                            - x[0].UV.Lerp(x[^1].UV, u).Lerp(y[^1].UV.Lerp(top[^1].UV, u), v);
                        PlannedVertex vertex = new(p);
                        interior.Add(vertex);
                        grid[col, row] = new(vertex, uv);
                    }
                }

                List<PlannedFace> quads = [];
                for (int row = 0; row < Steps; row++)
                {
                    for (int col = 0; col < Steps; col++)
                    {
                        Sample[] loop =
                        [
                            grid[col, row],
                            grid[col + 1, row],
                            grid[col + 1, row + 1],
                            grid[col, row + 1],
                        ];
                        if (!QuadFitsSweep(loop))
                        {
                            return false;
                        }
                        quads.Add(new(source, loop));
                    }
                }
                _vertices.AddRange(interior);
                _faces.AddRange(quads);
                return true;
            }

            private static Positions Coons(
                Positions x,
                Positions y,
                Positions right,
                Positions top,
                float u,
                float v,
                Positions origin,
                Positions endX,
                Positions endY,
                Positions anchor
            ) =>
                x.Lerp(top, v)
                    .Subtract(origin.Lerp(endX, u).Lerp(endY.Lerp(anchor, u), v))
                    .Add(y.Lerp(right, u));

            private sealed class PlannedVertex(Positions positions)
            {
                public Positions Positions { get; set; } = positions;
                public VertexID Id { get; set; }
            }

            private readonly record struct Positions(Vector3 Sharp, Vector3 Rounded, Vector3 Flat)
            {
                public Positions(Vector3 point)
                    : this(point, point, point) { }

                public Vector3 At(float shape) =>
                    shape <= 0.5f
                        ? Flat.Lerp(Rounded, 2f * shape)
                        : Rounded.Lerp(Sharp, 2f * shape - 1f);

                public Positions Add(Positions b) =>
                    new(Sharp + b.Sharp, Rounded + b.Rounded, Flat + b.Flat);

                public Positions Subtract(Positions b) =>
                    new(Sharp - b.Sharp, Rounded - b.Rounded, Flat - b.Flat);

                public Positions Scale(float scale) =>
                    new(Sharp * scale, Rounded * scale, Flat * scale);

                public Positions Lerp(Positions b, float t) =>
                    new(Sharp.Lerp(b.Sharp, t), Rounded.Lerp(b.Rounded, t), Flat.Lerp(b.Flat, t));
            }

            private readonly record struct Sample(PlannedVertex Vertex, Vector2 UV);

            private readonly record struct Cut(double Fraction, PlannedVertex Vertex);

            private readonly record struct PlannedFace(
                FaceID Source,
                Sample[] Loop,
                bool ReuseSource = false
            );

            private readonly record struct DirectedEdge(PlannedVertex From, PlannedVertex To)
            {
                public DirectedEdge Reversed => new(To, From);
            }
        }
    }
}
