using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private ConnectedBevel? CreateConnectedBevel(ReadOnlySpan<ulong> edgeIds, Basis basis)
    {
        if (basis.Determinant() == 0f)
        {
            return null;
        }

        HashSet<HalfEdgeID> selected = [];
        HashSet<FaceID> faceIds = [];
        foreach (ulong id in edgeIds)
        {
            HalfEdgeID first = new(id);
            HalfEdgeID second = _halfEdges.Get(first)->Twin;
            selected.Add(first);
            selected.Add(second);
            faceIds.Add(GetFace(first));
            faceIds.Add(GetFace(second));
        }

        ConnectedBevel bevel = new(this);
        bevel.CollectJunctions(selected, faceIds);
        Basis inverse = basis.Inverse();
        List<FaceID> orderedFaces = [.. faceIds];
        orderedFaces.Sort();
        foreach (FaceID face in orderedFaces)
        {
            if (!bevel.AddFace(face, selected, basis, inverse))
            {
                return null;
            }
        }
        return bevel.InitializeJunctions(basis) ? bevel : null;
    }

    private sealed partial class ConnectedBevel(HalfEdgeMesh mesh)
    {
        private readonly List<BevelFace> _faces = [];
        private readonly Dictionary<HalfEdgeID, List<BevelCorner>> _supports = [];
        private readonly Dictionary<HalfEdgeID, (BevelCorner Start, BevelCorner End)> _sides = [];

        public float WidthBound { get; private set; } = float.PositiveInfinity;

        public bool AddFace(FaceID face, HashSet<HalfEdgeID> selected, Basis basis, Basis inverse)
        {
            List<BevelCorner> corners = [];
            Vector3 origin = mesh.GetVertexPosition(
                mesh.GetOrigin(mesh._faces.Get(face)->Boundary)
            );
            Vector3 normal = Vector3.Zero;
            Vector3 previous = Vector3.Zero;
            Vector3 min = Vector3.Zero;
            Vector3 max = Vector3.Zero;
            foreach (HalfEdgeID edge in mesh.HalfEdges(face))
            {
                HalfEdge data = *mesh._halfEdges.Get(edge);
                Vector3 position = basis * (mesh.GetVertexPosition(data.Origin) - origin);
                normal += previous.Cross(position);
                previous = position;
                min = min.Min(position);
                max = max.Max(position);
                corners.Add(
                    new BevelCorner(edge, data.Origin, selected.Contains(edge), position, data.UV)
                );
            }
            WidthBound = MathF.Min(WidthBound, (max - min).Length());
            Vector3 xAxis = corners[1].Position.Normalized();
            Vector3 yAxis = normal.Normalized().Cross(xAxis).Normalized();
            if (yAxis == Vector3.Zero || !yAxis.IsFinite() || !float.IsFinite(WidthBound))
            {
                return false;
            }

            BevelFace plan = new(face, [.. corners], xAxis, yAxis, inverse);
            foreach (BevelCorner corner in plan.Corners)
            {
                corner.Point = new Vector2(corner.Position.Dot(xAxis), corner.Position.Dot(yAxis));
            }

            for (int index = 0; index < plan.Corners.Length; index++)
            {
                BevelCorner corner = plan.Corners[index];
                BevelCorner before = plan.Previous(index);
                BevelCorner after = plan.Next(index);
                if (corner.Selected)
                {
                    _sides.Add(corner.Edge, (corner, after));
                }
                if (!corner.Selected && !before.Selected)
                {
                    continue;
                }

                Vector2 incoming = LeftNormal(corner.Point - before.Point);
                Vector2 outgoing = LeftNormal(after.Point - corner.Point);
                bool bothSelected = corner.Selected && before.Selected;
                if (!bothSelected && AddSupport(corner, before, after, incoming, outgoing))
                {
                    continue;
                }

                // A reflex sector can place the support spoke behind the selected offset line.
                // End the rail on the bisector and cut back to the support spoke with a chord.
                corner.SupportChord = !bothSelected && _junctions.ContainsKey(corner.Original);
                if (
                    (!bothSelected && !corner.SupportChord)
                    || !GeometryMath.TryMiterOffset(incoming, outgoing, out Vector2 offset)
                )
                {
                    return false;
                }
                corner.Offset = offset;
                corner.LocalOffset = plan.LocalOffset(corner.Offset);
                corner.UvOffset = MeasureMiterUv(plan.Corners, corner, before, after);
            }
            _faces.Add(plan);
            return true;
        }

        private static Vector2 LeftNormal(Vector2 direction) =>
            new Vector2(-direction.Y, direction.X).Normalized();

        private bool AddSupport(
            BevelCorner corner,
            BevelCorner before,
            BevelCorner after,
            Vector2 incoming,
            Vector2 outgoing
        )
        {
            bool fromStart = before.Selected;
            BevelCorner other = fromStart ? after : before;
            Vector2 leg = other.Point - corner.Point;
            float depth = leg.Dot(fromStart ? incoming : outgoing);
            if (!(depth > 0f))
            {
                return false;
            }
            corner.Offset = leg / depth;
            HalfEdgeID side = fromStart ? corner.Edge : before.Edge;
            MeshEdge support = mesh.GetEdge(side);
            corner.Support = support.First;
            corner.SupportStart = fromStart == (side == support.First);
            corner.SupportRate = 1d / depth;
            if (!_supports.TryGetValue(support.First, out List<BevelCorner>? cuts))
            {
                cuts = [];
                _supports.Add(support.First, cuts);
            }
            cuts.Add(corner);
            return true;
        }

        private static Vector2 MeasureMiterUv(
            BevelCorner[] corners,
            BevelCorner corner,
            BevelCorner before,
            BevelCorner after,
            Vector2? offset = null
        )
        {
            Vector2 b = after.Point - corner.Point;
            Vector2 a = before.Point - corner.Point;
            double area = GeometryMath.Cross(a, b);
            if (Math.Abs(area) < 0.000001d * a.Length() * b.Length())
            {
                // A straight section of a chain can have a collinear corner.
                foreach (BevelCorner candidate in corners)
                {
                    Vector2 leg = candidate.Point - corner.Point;
                    double candidateArea = GeometryMath.Cross(leg, b);
                    if (Math.Abs(candidateArea) > Math.Abs(area))
                    {
                        a = leg;
                        before = candidate;
                        area = candidateArea;
                    }
                }
            }
            return area == 0d
                ? Vector2.Zero
                : (before.UV - corner.UV)
                    * (float)(GeometryMath.Cross(offset ?? corner.Offset, b) / area)
                    + (after.UV - corner.UV)
                        * (float)(GeometryMath.Cross(a, offset ?? corner.Offset) / area);
        }

        public bool Fits(float width)
        {
            foreach (List<BevelCorner> cuts in _supports.Values)
            {
                double start = 0d;
                double end = 0d;
                foreach (BevelCorner corner in cuts)
                {
                    double fraction = corner.SupportRate * width;
                    if (corner.SupportStart)
                    {
                        start = Math.Max(start, fraction);
                    }
                    else
                    {
                        end = Math.Max(end, fraction);
                    }
                }
                if (start + end >= 0.999999d)
                {
                    return false;
                }
            }
            foreach (BevelFace face in _faces)
            {
                if (!face.HasSupportChord && !face.Fits(width))
                {
                    return false;
                }
            }
            return JunctionsFit(width);
        }

        public string? Apply(BevelOptions options)
        {
            if (!Fits(options.Width))
            {
                return "Reduce Width so the bevel cuts fit without crossing or collapsing a face.";
            }
            if (_junctions.Count != 0)
            {
                return ApplyJunctions(options);
            }

            foreach (BevelFace face in _faces)
            {
                foreach (BevelCorner corner in face.Corners)
                {
                    if (corner.Offset == Vector2.Zero)
                    {
                        continue;
                    }
                    corner.Rails = new VertexID[options.Steps];
                    if (!corner.Support.IsValid)
                    {
                        Vector3 origin = mesh.GetVertexPosition(corner.Original);
                        for (int step = 1; step <= options.Steps; step++)
                        {
                            float distance = options.Width * ((float)step / options.Steps);
                            corner.Rails[step - 1] = mesh.AddVertex(
                                origin + corner.LocalOffset * distance
                            );
                        }
                    }
                }
            }
            foreach ((HalfEdgeID support, List<BevelCorner> cuts) in _supports)
            {
                SplitSupport(support, cuts, options);
            }
            foreach (BevelFace face in _faces)
            {
                WriteFace(face, options);
            }
            if (options.Shape < 1f)
            {
                ShapeStrips(options);
            }
            return null;
        }

        private void SplitSupport(HalfEdgeID edge, List<BevelCorner> corners, BevelOptions options)
        {
            List<SupportCut> cuts = new(corners.Count * options.Steps);
            foreach (BevelCorner corner in corners)
            {
                for (int step = 0; step < options.Steps; step++)
                {
                    double distance = options.Width * ((step + 1d) / options.Steps);
                    double fraction = corner.SupportRate * distance;
                    cuts.Add(
                        new SupportCut(corner.SupportStart ? fraction : 1d - fraction, corner, step)
                    );
                }
            }
            cuts.Sort(static (first, second) => first.Fraction.CompareTo(second.Fraction));
            double previous = 0d;
            VertexID vertex = default;
            foreach (SupportCut cut in cuts)
            {
                // The two faces sharing a support edge can have the same cut, such as
                // two vertical faces meeting below the corner of a box.
                double tolerance = 0.000001d * Math.Min(cut.Fraction, 1d - cut.Fraction);
                if (cut.Fraction - previous > tolerance)
                {
                    edge = mesh.SplitEdge(
                        edge,
                        (float)((cut.Fraction - previous) / (1d - previous))
                    );
                    vertex = mesh.GetOrigin(edge);
                    previous = cut.Fraction;
                }
                cut.Corner.Rails![cut.Step] = vertex;
            }
        }

        private void WriteFace(BevelFace face, BevelOptions options)
        {
            // Reuse the original face's boundary half-edges and their corner UVs.
            Dictionary<(VertexID, VertexID), HalfEdgeID> edges = [];
            Dictionary<VertexID, VertexID> boundary = [];
            Dictionary<VertexID, Vector2> uvs = [];
            foreach (HalfEdgeID id in mesh.HalfEdges(face.Id))
            {
                HalfEdge edge = *mesh._halfEdges.Get(id);
                VertexID next = mesh.GetOrigin(edge.Next);
                boundary.Add(edge.Origin, next);
                edges.Add((edge.Origin, next), id);
                uvs.Add(edge.Origin, edge.UV);
            }
            foreach (BevelCorner corner in face.Corners)
            {
                if (corner.Rails is null || corner.Support.IsValid)
                {
                    continue;
                }
                for (int step = 1; step <= options.Steps; step++)
                {
                    float distance = options.Width * ((float)step / options.Steps);
                    uvs.Add(corner.Rail(step), corner.UV + corner.UvOffset * distance);
                }
            }

            uint materialId = mesh.GetFaceMaterialId(face.Id);
            List<VertexID> loop = [];
            for (int index = 0; index < face.Corners.Length; index++)
            {
                BevelCorner start = face.Corners[index];
                BevelCorner end = face.Next(index);
                if (!start.Selected)
                {
                    continue;
                }
                for (int step = 1; step <= options.Steps; step++)
                {
                    loop.Add(start.Rail(step - 1));
                    AppendSide(end.Rail(step - 1), end.Rail(step), end.Support.IsValid);
                    loop.Add(end.Rail(step));
                    AppendSide(start.Rail(step), start.Rail(step - 1), start.Support.IsValid);
                    WriteLoop(mesh._faces.Add(new Face { MaterialId = materialId }));
                }
            }

            for (int index = 0; index < face.Corners.Length; index++)
            {
                BevelCorner start = face.Corners[index];
                AppendSide(
                    start.Rail(options.Steps),
                    face.Next(index).Rail(options.Steps),
                    !start.Selected
                );
            }
            WriteLoop(face.Id);

            void AppendSide(VertexID from, VertexID to, bool onBoundary)
            {
                loop.Add(from);
                if (onBoundary)
                {
                    for (
                        VertexID current = boundary[from];
                        current != to;
                        current = boundary[current]
                    )
                    {
                        loop.Add(current);
                    }
                }
            }

            void WriteLoop(FaceID id)
            {
                Debug.Assert(loop.Count >= 3);
                HalfEdgeID first = default;
                HalfEdgeID previous = default;
                for (int index = 0; index < loop.Count; index++)
                {
                    VertexID origin = loop[index];
                    VertexID destination = loop[(index + 1) % loop.Count];
                    if (!edges.TryGetValue((origin, destination), out HalfEdgeID edge))
                    {
                        edge = AddInteriorEdge(origin, destination, uvs, edges);
                    }
                    mesh._halfEdges.GetMutable(edge)->Face = id;
                    if (previous.IsValid)
                    {
                        mesh.LinkHalfEdges(previous, edge);
                    }
                    else
                    {
                        first = edge;
                    }
                    previous = edge;
                }
                mesh.LinkHalfEdges(previous, first);
                mesh._faces.GetMutable(id)->Boundary = first;
                loop.Clear();
            }
        }

        private HalfEdgeID AddInteriorEdge(
            VertexID origin,
            VertexID destination,
            Dictionary<VertexID, Vector2> uvs,
            Dictionary<(VertexID, VertexID), HalfEdgeID> edges
        )
        {
            HalfEdgeID first = mesh._halfEdges.Add(
                new HalfEdge { Origin = origin, UV = uvs[origin] }
            );
            HalfEdgeID second = mesh._halfEdges.Add(
                new HalfEdge
                {
                    Origin = destination,
                    Twin = first,
                    UV = uvs[destination],
                }
            );
            mesh._halfEdges.GetMutable(first)->Twin = second;
            mesh._vertices.GetMutable(origin)->Outgoing = first;
            mesh._vertices.GetMutable(destination)->Outgoing = second;
            edges.Add((origin, destination), first);
            edges.Add((destination, origin), second);
            return first;
        }

        private void ShapeStrips(BevelOptions options)
        {
            List<(VertexID Vertex, Vector3 Position)> profile = [];
            HashSet<VertexID> outside = [];
            foreach ((BevelCorner start, BevelCorner end) in _sides.Values)
            {
                outside.Add(start.Rail(options.Steps));
                outside.Add(end.Rail(options.Steps));
            }

            foreach ((HalfEdgeID side, (BevelCorner start, BevelCorner end)) in _sides)
            {
                HalfEdgeID twin = mesh._halfEdges.Get(side)->Twin;
                if (side.CompareTo(twin) > 0)
                {
                    continue;
                }
                (BevelCorner backStart, BevelCorner backEnd) = _sides[twin];
                BevelRail[] first = new BevelRail[options.Steps + 1];
                BevelRail[] second = new BevelRail[options.Steps + 1];
                for (int step = 0; step < first.Length; step++)
                {
                    first[step] = new BevelRail(start.Rail(step), end.Rail(step));
                    second[step] = new BevelRail(backStart.Rail(step), backEnd.Rail(step));
                }
                mesh.AddEndpointProfile(profile, first, second, options, atStart: true);
                mesh.AddEndpointProfile(profile, first, second, options, atStart: false);
            }

            Dictionary<VertexID, (Vector3 Sum, int Count)> joined = [];
            // Each side proposes a profile. A shared miter has one position and
            // the outer rails stay fixed at the requested width.
            foreach ((VertexID vertex, Vector3 position) in profile)
            {
                if (!outside.Contains(vertex))
                {
                    (Vector3 sum, int count) = joined.GetValueOrDefault(vertex);
                    joined[vertex] = (sum + position, count + 1);
                }
            }
            foreach ((VertexID vertex, (Vector3 sum, int count)) in joined)
            {
                mesh.SetVertexPosition(vertex, sum / count);
            }
        }

        private readonly record struct SupportCut(double Fraction, BevelCorner Corner, int Step);
    }

    private sealed class BevelCorner(
        HalfEdgeID edge,
        VertexID vertex,
        bool selected,
        Vector3 position,
        Vector2 uv
    )
    {
        public HalfEdgeID Edge { get; } = edge;
        public VertexID Original { get; } = vertex;
        public bool Selected { get; } = selected;
        public Vector3 Position { get; } = position;
        public Vector2 UV { get; } = uv;
        public Vector2 Point { get; set; }
        public Vector2 Offset { get; set; }
        public HalfEdgeID Support { get; set; }
        public bool SupportStart { get; set; }
        public bool SupportChord { get; set; }
        public double SupportRate { get; set; }
        public Vector3 LocalOffset { get; set; }
        public Vector2 UvOffset { get; set; }
        public VertexID[]? Rails { get; set; }

        public VertexID Rail(int step) => step == 0 || Rails is null ? Original : Rails[step - 1];
    }

    private sealed class BevelFace(
        FaceID id,
        BevelCorner[] corners,
        Vector3 xAxis,
        Vector3 yAxis,
        Basis inverse
    )
    {
        public FaceID Id { get; } = id;
        public BevelCorner[] Corners { get; } = corners;
        public float Extent { get; } = corners.Max(corner => corner.Position.Length());
        public bool HasSupportChord { get; } = corners.Any(corner => corner.SupportChord);

        public Vector3 LocalOffset(Vector2 offset) =>
            inverse * (xAxis * offset.X + yAxis * offset.Y);

        public BevelCorner Previous(int index) =>
            Corners[(index + Corners.Length - 1) % Corners.Length];

        public BevelCorner Next(int index) => Corners[(index + 1) % Corners.Length];

        public bool Fits(float width)
        {
            List<(Vector2 Start, Vector2 End)> outline = [];
            List<(Vector2 Start, Vector2 End)> rails = [];
            float tolerance = MathF.Max(0.0000001f, width * 0.000001f);
            for (int index = 0; index < Corners.Length; index++)
            {
                BevelCorner start = Corners[index];
                BevelCorner end = Next(index);
                Vector2 a = start.Point + start.Offset * width;
                Vector2 b = end.Point + end.Offset * width;
                Vector2 direction = (end.Point - start.Point).Normalized();
                if ((b - a).Dot(direction) <= tolerance)
                {
                    return false;
                }
                if (start.Selected)
                {
                    outline.Add((start.Point, end.Point));
                    rails.Add((a, b));
                    if (Previous(index).Selected)
                    {
                        rails.Add((start.Point, a));
                    }
                }
                else
                {
                    if (start.Support.IsValid && Previous(index).Selected)
                    {
                        outline.Add((start.Point, a));
                    }
                    outline.Add((a, b));
                    if (end.Selected)
                    {
                        outline.Add((b, end.Point));
                    }
                }
            }

            // Test the outermost cuts and miter seams in the plane of the original face.
            for (int index = 0; index < rails.Count; index++)
            {
                var rail = rails[index];
                if (!ContainsPoint((rail.Start + rail.End) * 0.5f))
                {
                    return false;
                }
                foreach (var segment in outline)
                {
                    if (GeometryMath.SegmentsConflict(rail, segment, tolerance))
                    {
                        return false;
                    }
                }
                for (int other = 0; other < index; other++)
                {
                    if (GeometryMath.SegmentsConflict(rail, rails[other], tolerance))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        public bool ContainsPoint(Vector2 point)
        {
            bool inside = false;
            for (int index = 0; index < Corners.Length; index++)
            {
                Vector2 a = Corners[index].Point;
                Vector2 b = Next(index).Point;
                if (
                    (a.Y > point.Y) != (b.Y > point.Y)
                    && point.X < a.X + (b.X - a.X) * ((point.Y - a.Y) / (b.Y - a.Y))
                )
                {
                    inside = !inside;
                }
            }
            return inside;
        }
    }
}
