using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private const int BridgeSearchBudget = 2_000_000;
    private const int BridgePathsPerAlignment = 3;

    internal string? FindBridge(ReadOnlySpan<ulong> selection, out VertexID[][]? bridge)
    {
        bridge = null;
        if (FindBridgeSides(selection, out List<BridgeSide> sides) is { } error)
        {
            return error;
        }

        bool splitChain = sides.Count == 1 && !sides[0].Closed;
        if (!splitChain && (sides.Count != 2 || sides[0].Closed != sides[1].Closed))
        {
            return "Select two separate open chains or two complete boundary loops.";
        }

        HashSet<VertexID> vertices = [];
        foreach (BridgeSide side in sides)
        {
            foreach (
                VertexID vertex in side.Vertices.AsSpan(
                    0,
                    side.Vertices.Length - (side.Closed ? 1 : 0)
                )
            )
            {
                if (!vertices.Add(vertex))
                {
                    return "The bridge sides must be simple and separate.";
                }
            }
        }

        MeshTriangleTree surface = new([.. BridgeTriangles(Triangulate())]);
        int budget = BridgeSearchBudget;
        bool limitReached = false;
        if (splitChain)
        {
            VertexID[] chain = sides[0].Vertices;
            if (CanUseBridgeConnector(chain[0], chain[^1], true, false))
            {
                foreach (int split in OrderBridgeSplits(chain))
                {
                    long gridSize =
                        (long)(split + 1) * (chain.Length - split) * BridgePathsPerAlignment;
                    bool equalSides = split * 2 == chain.Length - 1;
                    if (gridSize > budget && (!equalSides || split + 1 > budget))
                    {
                        limitReached = true;
                        continue;
                    }
                    bridge = FindBridgeBetweenSides(
                        chain[..(split + 1)],
                        chain[split..],
                        closed: false,
                        surface,
                        ref budget,
                        ref limitReached
                    );
                    if (bridge is not null)
                    {
                        break;
                    }
                }
            }
        }
        else
        {
            bridge = FindBridgeBetweenSides(
                sides[0].Vertices,
                sides[1].Vertices,
                sides[0].Closed,
                surface,
                ref budget,
                ref limitReached
            );
        }
        if (bridge is not null)
        {
            return null;
        }
        return limitReached
            ? "No bridge was found within the search limit. Try selecting fewer edges."
            : "These edges cannot be bridged without overlaps or invalid topology.";
    }

    private int[] OrderBridgeSplits(VertexID[] chain)
    {
        float[] progress = BridgeProgress(chain);
        float midpoint = progress[^1] * 0.5f;
        int[] splits = new int[chain.Length - 2];
        for (int index = 0; index < splits.Length; index++)
        {
            splits[index] = index + 1;
        }
        Array.Sort(
            splits,
            (a, b) =>
            {
                int byBalance = MathF
                    .Abs(progress[a] - midpoint)
                    .CompareTo(MathF.Abs(progress[b] - midpoint));
                return byBalance != 0 ? byBalance : a.CompareTo(b);
            }
        );
        return splits;
    }

    private VertexID[][]? FindBridgeBetweenSides(
        VertexID[] first,
        VertexID[] second,
        bool closed,
        MeshTriangleTree surface,
        ref int budget,
        ref bool limitReached
    )
    {
        Array.Reverse(second);
        int offsets = closed ? second.Length - 1 : 1;
        VertexID[][]? bridge = null;
        double best = double.PositiveInfinity;
        long gridSize = (long)first.Length * second.Length * BridgePathsPerAlignment;
        double scale =
            BridgeProgress(first)[^1] / (first.Length - 1)
            + BridgeProgress(second)[^1] / (second.Length - 1);
        int[] alignments = new int[offsets];
        for (int i = 0; i < offsets; i++)
        {
            alignments[i] = i;
        }
        if (closed && (long)offsets * first.Length > budget)
        {
            Array.Sort(
                alignments,
                (a, b) =>
                    BridgeConnectorLength(first[0], second[a])
                        .CompareTo(BridgeConnectorLength(first[0], second[b]))
            );
        }
        if (first.Length == second.Length)
        {
            foreach (int index in alignments)
            {
                if (budget < first.Length)
                {
                    limitReached = true;
                    break;
                }
                budget -= first.Length;
                VertexID[] aligned = closed ? RotateBridgeLoop(second, index) : second;
                VertexID[][] quads = new VertexID[first.Length - 1][];
                bool valid = true;
                double cost = 0;
                for (int i = 0; i < quads.Length; i++)
                {
                    quads[i] = BridgeCorners(first[i], first[i + 1], aligned[i], aligned[i + 1]);
                    if (
                        !CanUseBridgeConnector(first[i], aligned[i], !closed && i == 0, false)
                        || !TryScoreBridgeFace(quads[i], surface, out double faceCost)
                    )
                    {
                        valid = false;
                        break;
                    }
                    cost += BridgeConnectorLength(first[i + 1], aligned[i + 1]) / scale + faceCost;
                }
                if (
                    valid
                    && cost < best
                    && CanUseBridgeConnector(first[^1], aligned[^1], !closed, true)
                    && IsValidBridge(quads, surface)
                )
                {
                    bridge = quads;
                    best = cost;
                }
            }
        }
        if (bridge is not null)
        {
            return bridge;
        }

        foreach (int index in alignments)
        {
            if (gridSize > budget)
            {
                limitReached = true;
                break;
            }
            budget -= (int)gridSize;
            VertexID[] aligned = closed ? RotateBridgeLoop(second, index) : second;
            foreach (
                BridgeStrip candidate in FindBridgeStrips(first, aligned, closed, surface, scale)
            )
            {
                if (candidate.Cost < best && IsValidBridge(candidate.Faces, surface))
                {
                    bridge = candidate.Faces;
                    best = candidate.Cost;
                    break;
                }
            }
        }
        return bridge;
    }

    private string? FindBridgeSides(ReadOnlySpan<ulong> selection, out List<BridgeSide> sides)
    {
        sides = [];
        HashSet<HalfEdgeID> selected = new(selection.Length);
        foreach (ulong id in selection)
        {
            HalfEdgeID edge = GetBoundaryHalfEdge(new HalfEdgeID(id));
            if (!edge.IsValid || !GetFace(_halfEdges.Get(edge)->Twin).IsValid)
            {
                return "Select boundary edges with exactly one incident face.";
            }
            if (!(BridgeConnectorLength(GetOrigin(edge), GetDestination(edge)) > 0))
            {
                return "The selected boundary contains a zero-length edge.";
            }
            selected.Add(edge);
        }
        if (selected.Count < 2)
        {
            return "Select two boundary edges, chains, or loops.";
        }

        List<HalfEdgeID> ordered = [.. selected];
        ordered.Sort();
        foreach (HalfEdgeID edge in ordered)
        {
            if (selected.Contains(edge) && !selected.Contains(_halfEdges.Get(edge)->Previous))
            {
                sides.Add(TakeBridgeSide(edge, selected));
            }
        }
        foreach (HalfEdgeID edge in ordered)
        {
            if (selected.Contains(edge))
            {
                sides.Add(TakeBridgeSide(edge, selected));
            }
        }
        return null;
    }

    private BridgeSide TakeBridgeSide(HalfEdgeID start, HashSet<HalfEdgeID> remaining)
    {
        List<VertexID> vertices = [GetOrigin(start)];
        HalfEdgeID edge = start;
        while (remaining.Remove(edge))
        {
            vertices.Add(GetDestination(edge));
            edge = _halfEdges.Get(edge)->Next;
        }
        return new(vertices.ToArray(), edge == start);
    }

    private readonly record struct BridgeSide(VertexID[] Vertices, bool Closed);

    private static VertexID[] RotateBridgeLoop(VertexID[] loop, int offset)
    {
        VertexID[] rotated = new VertexID[loop.Length];
        loop.AsSpan(offset, loop.Length - 1 - offset).CopyTo(rotated);
        loop.AsSpan(0, offset + 1).CopyTo(rotated.AsSpan(loop.Length - 1 - offset));
        return rotated;
    }

    private List<BridgeStrip> FindBridgeStrips(
        VertexID[] first,
        VertexID[] second,
        bool closed,
        MeshTriangleTree surface,
        double scale
    )
    {
        int width = second.Length;
        int finalA = first.Length - 1;
        int finalB = second.Length - 1;
        if (!CanUseBridgeConnector(first[0], second[0], !closed, false))
        {
            return [];
        }

        BridgeStep[] steps = new BridgeStep[first.Length * width * BridgePathsPerAlignment];
        steps[0] = new(0, BridgeMove.Start, 0);
        float[] firstProgress = BridgeProgress(first);
        float[] secondProgress = BridgeProgress(second);
        for (int a = 0; a <= finalA; a++)
        {
            for (int b = 0; b <= finalB; b++)
            {
                if (At(a, b)[0].Move == BridgeMove.None)
                {
                    continue;
                }
                TryStep(a, b, 1, 1, BridgeMove.Both);
                TryStep(a, b, 1, 0, BridgeMove.First);
                TryStep(a, b, 0, 1, BridgeMove.Second);
            }
        }

        List<BridgeStrip> strips = [];
        Span<BridgeStep> final = At(finalA, finalB);
        for (
            int option = 0;
            option < final.Length && final[option].Move != BridgeMove.None;
            option++
        )
        {
            List<VertexID[]> faces = [];
            int a = finalA;
            int b = finalB;
            int rank = option;
            while (a != 0 || b != 0)
            {
                BridgeStep step = At(a, b)[rank];
                int previousA = a - (step.Move == BridgeMove.Second ? 0 : 1);
                int previousB = b - (step.Move == BridgeMove.First ? 0 : 1);
                faces.Add(BridgeCorners(first[previousA], first[a], second[previousB], second[b]));
                (a, b, rank) = (previousA, previousB, step.PreviousRank);
            }
            faces.Reverse();
            strips.Add(new(faces.ToArray(), final[option].Cost));
        }
        return strips;

        Span<BridgeStep> At(int a, int b) =>
            steps.AsSpan((a * width + b) * BridgePathsPerAlignment, BridgePathsPerAlignment);

        void TryStep(int a, int b, int advanceA, int advanceB, BridgeMove move)
        {
            int nextA = a + advanceA;
            int nextB = b + advanceB;
            if (nextA > finalA || nextB > finalB)
            {
                return;
            }
            bool terminal = nextA == finalA && nextB == finalB;
            VertexID nextFirst = first[nextA];
            VertexID nextSecond = second[nextB];
            if (
                (closed && ((nextA == finalA && nextB == 0) || (nextB == finalB && nextA == 0)))
                || (first[^1] == second[^1] && !terminal && (nextA == finalA || nextB == finalB))
                || (nextFirst == nextSecond && !terminal)
                || !CanUseBridgeConnector(nextFirst, nextSecond, terminal && !closed, true)
            )
            {
                return;
            }

            double progress =
                firstProgress[nextA] / firstProgress[^1]
                - secondProgress[nextB] / secondProgress[^1];
            double cost =
                BridgeConnectorLength(nextFirst, nextSecond) / scale
                + progress * progress
                + (move == BridgeMove.Both ? 0 : 2);
            Span<BridgeStep> from = At(a, b);
            Span<BridgeStep> to = At(nextA, nextB);
            if (to[^1].Move != BridgeMove.None && from[0].Cost + cost >= to[^1].Cost)
            {
                return;
            }
            Span<VertexID> corners = stackalloc VertexID[4];
            int count = WriteBridgeCorners(corners, first[a], nextFirst, second[b], nextSecond);
            if (!TryScoreBridgeFace(corners[..count], surface, out double faceCost))
            {
                return;
            }

            cost += faceCost;
            // Keep alternatives so a locally valid path can be replaced if the
            // complete strip intersects itself or closes into invalid topology.
            int insert = 0;
            for (int rank = 0; rank < from.Length && from[rank].Move != BridgeMove.None; rank++)
            {
                double candidateCost = from[rank].Cost + cost;
                while (
                    insert < to.Length
                    && to[insert].Move != BridgeMove.None
                    && to[insert].Cost <= candidateCost
                )
                {
                    insert++;
                }
                if (insert == to.Length)
                {
                    break;
                }
                to[insert..^1].CopyTo(to[(insert + 1)..]);
                to[insert] = new(candidateCost, move, rank);
                insert++;
            }
        }
    }

    private enum BridgeMove : byte
    {
        None,
        Start,
        Both,
        First,
        Second,
    }

    private readonly record struct BridgeStep(double Cost, BridgeMove Move, int PreviousRank);

    private readonly record struct BridgeStrip(VertexID[][] Faces, double Cost);

    private float[] BridgeProgress(VertexID[] side)
    {
        float[] progress = new float[side.Length];
        for (int index = 1; index < side.Length; index++)
        {
            progress[index] =
                progress[index - 1]
                + GetVertexPosition(side[index - 1]).DistanceTo(GetVertexPosition(side[index]));
        }
        return progress;
    }

    private double BridgeConnectorLength(VertexID first, VertexID second) =>
        GetVertexPosition(first).DistanceTo(GetVertexPosition(second));

    private bool CanUseBridgeConnector(VertexID first, VertexID second, bool end, bool forward)
    {
        if (first == second)
        {
            return end;
        }
        HalfEdgeID edge = forward ? FindHalfEdge(first, second) : FindHalfEdge(second, first);
        return !edge.IsValid
            || (
                end
                && GetBoundaryHalfEdge(edge) == edge
                && GetFace(_halfEdges.Get(edge)->Twin).IsValid
            );
    }

    private static VertexID[] BridgeCorners(VertexID a, VertexID nextA, VertexID b, VertexID nextB)
    {
        Span<VertexID> corners = stackalloc VertexID[4];
        return corners[..WriteBridgeCorners(corners, a, nextA, b, nextB)].ToArray();
    }

    private static int WriteBridgeCorners(
        Span<VertexID> corners,
        VertexID a,
        VertexID nextA,
        VertexID b,
        VertexID nextB
    )
    {
        corners[0] = a;
        if (a == b)
        {
            corners[1] = nextA;
            corners[2] = nextB;
            return 3;
        }
        if (nextA == nextB || b == nextB)
        {
            corners[1] = nextA;
            corners[2] = b;
            return 3;
        }
        if (a == nextA)
        {
            corners[1] = nextB;
            corners[2] = b;
            return 3;
        }
        corners[1] = nextA;
        corners[2] = nextB;
        corners[3] = b;
        return 4;
    }

    private static List<MeshTriangle> BridgeTriangles(TriangulatedMesh mesh)
    {
        List<MeshTriangle> triangles = new(mesh.Indices.Length / 3);
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector3 a = mesh.Vertices[mesh.Indices[i]];
            Vector3 b = mesh.Vertices[mesh.Indices[i + 1]];
            Vector3 c = mesh.Vertices[mesh.Indices[i + 2]];
            Vector3 normal = (b - a).Cross(c - a).Normalized();
            if (normal != Vector3.Zero)
            {
                triangles.Add(new(a, b, c, normal));
            }
        }
        return triangles;
    }

    private bool TryScoreBridgeFace(
        ReadOnlySpan<VertexID> corners,
        MeshTriangleTree surface,
        out double cost
    )
    {
        cost = 0;
        Vector3 a = GetVertexPosition(corners[0]);
        Vector3 b = GetVertexPosition(corners[1]);
        Vector3 c = GetVertexPosition(corners[2]);
        Vector3 normal = (b - a).Cross(c - a);
        float length = MathF.Max(
            a.DistanceSquaredTo(b),
            MathF.Max(b.DistanceSquaredTo(c), c.DistanceSquaredTo(a))
        );
        if (!(normal.Length() > length * 0.000001f))
        {
            return false;
        }

        if (corners.Length == 4)
        {
            Vector3 d = GetVertexPosition(corners[3]);
            Vector3 other = (c - a).Cross(d - a);
            if (!(other.Length() > length * 0.000001f) || normal.Dot(other) <= 0)
            {
                return false;
            }
            if (surface.Overlaps(new MeshTriangle(a, c, d, other.Normalized())))
            {
                return false;
            }
        }
        cost = 0.1 * Math.Log(1.0 + length / normal.Length());
        return !surface.Overlaps(new MeshTriangle(a, b, c, normal.Normalized()));
    }

    private bool IsValidBridge(VertexID[][] bridge, MeshTriangleTree original)
    {
        using MeshRecording recording = BeginRecording();
        if (!TryBuildBridge(bridge, out FaceID[] faces) || FindTopologyError() is not null)
        {
            return false;
        }

        List<MeshTriangle> surface = [];
        for (int index = 0; index < faces.Length; index++)
        {
            List<MeshTriangle> triangles = BridgeTriangles(Triangulate(faces[index]));
            if (triangles.Count != bridge[index].Length - 2)
            {
                return false;
            }
            surface.AddRange(triangles);
        }
        return !surface.Exists(original.Overlaps)
            && !new MeshTriangleTree([.. surface]).HasOverlap();
    }

    internal MeshRecording BeginBridge(VertexID[][] bridge)
    {
        MeshRecording recording = BeginRecording();
        try
        {
            if (!TryBuildBridge(bridge, out _))
            {
                throw new InvalidOperationException("The bridge no longer matches the mesh.");
            }
            return recording;
        }
        catch
        {
            recording.Dispose();
            throw;
        }
    }

    // Assemble the whole strip before reconnecting the boundary. A triangle in
    // the middle of a valid strip can create a disconnected fan on its own.
    private bool TryBuildBridge(VertexID[][] bridge, out FaceID[] faces)
    {
        faces = new FaceID[bridge.Length];
        Dictionary<(VertexID, VertexID), HalfEdgeID> edges = [];
        HashSet<HalfEdgeID> used = [];
        HashSet<HalfEdgeID> boundary = [];
        Dictionary<VertexID, HalfEdgeID> outgoing = [];
        HalfEdgeID[][] loops = new HalfEdgeID[bridge.Length][];
        for (int i = 0; i < bridge.Length; i++)
        {
            VertexID[] corners = bridge[i];
            loops[i] = new HalfEdgeID[corners.Length];
            for (int j = 0; j < corners.Length; j++)
            {
                VertexID vertex = corners[j];
                VertexID next = corners[(j + 1) % corners.Length];
                if (vertex == next)
                {
                    return false;
                }
                if (!outgoing.ContainsKey(vertex))
                {
                    foreach (HalfEdgeID edge in HalfEdges(vertex))
                    {
                        if (!GetFace(edge).IsValid)
                        {
                            boundary.Add(edge);
                            boundary.Add(_halfEdges.Get(edge)->Previous);
                        }
                    }
                }

                if (!edges.TryGetValue((vertex, next), out HalfEdgeID side))
                {
                    side = FindHalfEdge(vertex, next);
                    if (!side.IsValid)
                    {
                        side = _halfEdges.Add(new HalfEdge { Origin = vertex });
                        HalfEdgeID twin = _halfEdges.Add(
                            new HalfEdge { Origin = next, Twin = side }
                        );
                        _halfEdges.GetMutable(side)->Twin = twin;
                        edges.Add((next, vertex), twin);
                        boundary.Add(side);
                        boundary.Add(twin);
                    }
                    edges.Add((vertex, next), side);
                }
                if (GetFace(side).IsValid || !used.Add(side))
                {
                    return false;
                }
                loops[i][j] = side;
                outgoing[vertex] = side;
            }
        }

        boundary.ExceptWith(used);
        Dictionary<VertexID, HalfEdgeID> boundaryOutgoing = new(boundary.Count);
        foreach (HalfEdgeID edge in boundary)
        {
            if (!boundaryOutgoing.TryAdd(GetOrigin(edge), edge))
            {
                return false;
            }
        }
        foreach (HalfEdgeID edge in boundary)
        {
            VertexID destination = GetDestination(edge);
            if (outgoing.ContainsKey(destination))
            {
                if (!boundaryOutgoing.TryGetValue(destination, out HalfEdgeID next))
                {
                    return false;
                }
                LinkHalfEdges(edge, next);
            }
        }

        Span<Vector2> uvs = stackalloc Vector2[4];
        for (int i = 0; i < bridge.Length; i++)
        {
            bool generated = GeneratePlanarUVs(bridge[i], uvs[..bridge[i].Length]);
            Debug.Assert(generated);
            uint? material = null;
            foreach (HalfEdgeID edge in loops[i])
            {
                HalfEdgeID twin = _halfEdges.Get(edge)->Twin;
                FaceID neighbor = GetFace(twin);
                if (neighbor.IsValid && !used.Contains(twin))
                {
                    uint adjacent = GetFaceMaterialId(neighbor);
                    material = material is null || material == adjacent ? adjacent : 0;
                }
            }
            faces[i] = _faces.Add(new Face { MaterialId = material ?? 0 });
            for (int j = 0; j < loops[i].Length; j++)
            {
                _halfEdges.GetMutable(loops[i][j])->UV = uvs[j];
            }
            SetFaceLoop(faces[i], loops[i]);
        }
        foreach ((VertexID vertex, HalfEdgeID edge) in outgoing)
        {
            _vertices.GetMutable(vertex)->Outgoing = edge;
        }
        return true;
    }
}
