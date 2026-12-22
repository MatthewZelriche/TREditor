using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace TREditor.Mesh;

internal readonly record struct BevelOptions(int Steps, float Shape, float Width)
{
    public const int MaxSteps = 32;
    public const double MinWidth = 0.001;
    public static BevelOptions Default => new(1, 0.5f, 0.1f);
}

internal sealed unsafe partial class HalfEdgeMesh
{
    // The caller owns the recording and rolls it back if any edge cannot be beveled.
    internal string? BevelEdges(ReadOnlySpan<ulong> edgeIds, Basis basis, BevelOptions options)
    {
        Debug.Assert(_isRecording);
        Debug.Assert(
            options.Steps is >= 1 and <= BevelOptions.MaxSteps
                && options.Shape is >= 0f and <= 1f
                && float.IsFinite(options.Width)
                && options.Width >= BevelOptions.MinWidth
        );

        ulong[] edges = OrderedBevelEdges(edgeIds);
        string? error = ValidateBevelEdges(edges, out bool connected);
        if (error is not null)
        {
            return error;
        }
        if (connected)
        {
            if (CreateConnectedBevel(edges, basis) is not { } plan)
            {
                return "The selected faces do not define usable bevel offsets.";
            }
            error = plan.Apply(options);
        }
        else if (!TryInsertBevel(edges, basis, options))
        {
            error = "Reduce Width so the bevel strips fit inside their faces.";
        }
        return error
            ?? (
                FindTopologyError() is null
                    ? null
                    : "The bevel could not preserve the mesh topology."
            );
    }

    internal string? FindBevelWidthLimit(ReadOnlySpan<ulong> edgeIds, Basis basis, out float limit)
    {
        Debug.Assert(!edgeIds.IsEmpty);
        limit = 0f;
        ulong[] edges = OrderedBevelEdges(edgeIds);
        string? error = ValidateBevelEdges(edges, out bool connected);
        if (error is not null)
        {
            return error;
        }
        const string noRoom = "There is no room to bevel the selected edges.";
        if (connected)
        {
            if (CreateConnectedBevel(edges, basis) is not { } plan)
            {
                return noRoom;
            }
            limit = FindFittingWidth(plan.WidthBound, plan.Fits);
            return limit >= BevelOptions.MinWidth ? null : noRoom;
        }

        float minDepth = float.PositiveInfinity;
        foreach (ulong id in edges)
        {
            HalfEdgeID first = new(id);
            HalfEdgeID second = _halfEdges.Get(first)->Twin;
            minDepth = MathF.Min(minDepth, MeasureBevelSide(first, basis).MinDepth);
            minDepth = MathF.Min(minDepth, MeasureBevelSide(second, basis).MinDepth);
        }

        // Leave enough room for the remaining face and for rounding during the cuts.
        limit = minDepth - MathF.Max(0.000002f, minDepth * 0.0001f);
        if (limit < BevelOptions.MinWidth)
        {
            return noRoom;
        }
        if (edges.Length == 1)
        {
            return null;
        }

        // Separate bevels can still meet as they cut into a shared face or edge.
        // Probe with one strip per side on a scratch mesh using the same cuts as the bevel.
        // TODO: Performance: We don't want to make a fully copy of the mesh if we can avoid it.
        using HalfEdgeMesh scratch = Copy();
        limit = FindFittingWidth(limit, width => scratch.CanFitBevel(edges, basis, width));
        return limit >= BevelOptions.MinWidth ? null : noRoom;
    }

    private ulong[] OrderedBevelEdges(ReadOnlySpan<ulong> edgeIds)
    {
        SortedSet<ulong> ordered = [];
        foreach (ulong id in edgeIds)
        {
            HalfEdge* edge = _halfEdges.Get(new HalfEdgeID(id));
            ordered.Add(edge is null ? id : Math.Min(id, edge->Twin.Value));
        }
        ulong[] result = new ulong[ordered.Count];
        ordered.CopyTo(result);
        return result;
    }

    private static float FindFittingWidth(float limit, Func<float, bool> fits)
    {
        float low = (float)BevelOptions.MinWidth;
        if (limit < low)
        {
            return 0f;
        }
        if (fits(limit))
        {
            return limit;
        }
        if (!fits(low))
        {
            return 0f;
        }
        float high = limit;
        while (high - low > MathF.Max(0.0001f, high * 0.00001f))
        {
            float middle = low + (high - low) * 0.5f;
            if (fits(middle))
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return MathF.Max((float)BevelOptions.MinWidth, low * 0.9999f);
    }

    private bool CanFitBevel(ReadOnlySpan<ulong> edgeIds, Basis basis, float width)
    {
        using MeshRecording recording = BeginRecording();
        return TryInsertBevel(edgeIds, basis, new BevelOptions(1, 1f, width));
    }

    private string? ValidateBevelEdges(ReadOnlySpan<ulong> edgeIds, out bool connected)
    {
        connected = false;
        Dictionary<VertexID, int> degrees = [];
        foreach (ulong id in edgeIds)
        {
            HalfEdgeID handle = new(id);
            HalfEdge* edge = _halfEdges.Get(handle);
            if (edge is null)
            {
                return "A selected edge is missing.";
            }
            HalfEdge* twin = _halfEdges.Get(edge->Twin);
            if (!edge->Face.IsValid || !twin->Face.IsValid)
            {
                return "Select edges with a face on each side.";
            }
            int startDegree = degrees.GetValueOrDefault(edge->Origin) + 1;
            int endDegree = degrees.GetValueOrDefault(twin->Origin) + 1;
            degrees[edge->Origin] = startDegree;
            degrees[twin->Origin] = endDegree;
            connected |= startDegree == 2 || endDegree == 2;
        }

        foreach (ulong id in edgeIds)
        {
            HalfEdge* edge = _halfEdges.Get(new HalfEdgeID(id));
            HalfEdge* twin = _halfEdges.Get(edge->Twin);
            if (
                (degrees[edge->Origin] == 1 && edge->Previous == _halfEdges.Get(twin->Next)->Twin)
                || (
                    degrees[twin->Origin] == 1 && edge->Next == _halfEdges.Get(twin->Previous)->Twin
                )
            )
            {
                return "The two sides need separate edges at each endpoint.";
            }
        }
        return null;
    }

    private bool TryInsertBevel(ReadOnlySpan<ulong> edgeIds, Basis basis, BevelOptions options)
    {
        List<(VertexID Vertex, Vector3 Position)> profile = [];
        float clearance = options.Width + MathF.Max(0.000001f, options.Width * 0.000001f);
        foreach (ulong id in edgeIds)
        {
            HalfEdgeID first = new(id);
            HalfEdgeID second = _halfEdges.Get(first)->Twin;
            BevelSide firstSide = MeasureBevelSide(first, basis);
            BevelSide secondSide = MeasureBevelSide(second, basis);
            if (firstSide.MinDepth <= clearance || secondSide.MinDepth <= clearance)
            {
                return false;
            }

            BevelRail[] firstRails = InsertBevelRails(first, firstSide, options);
            BevelRail[] secondRails = InsertBevelRails(second, secondSide, options);
            if (options.Shape < 1f)
            {
                AddEndpointProfile(profile, firstRails, secondRails, options, atStart: true);
                AddEndpointProfile(profile, firstRails, secondRails, options, atStart: false);
            }
        }

        // Leave faces in their original planes until every cut has been measured and inserted.
        foreach ((VertexID vertex, Vector3 position) in profile)
        {
            SetVertexPosition(vertex, position);
        }
        return true;
    }

    private BevelSide MeasureBevelSide(HalfEdgeID edge, Basis basis)
    {
        Vector3 origin = GetVertexPosition(GetOrigin(edge));
        Vector3 localEdge = GetVertexPosition(GetDestination(edge)) - origin;
        Vector3 direction = (basis * localEdge).Normalized();
        Vector3 inward =
            basis * GetFaceAreaNormal(GetFace(edge)).Normalized().Cross(localEdge.Normalized());
        inward = (inward - direction * direction.Dot(inward)).Normalized();
        if (inward == Vector3.Zero || !inward.IsFinite())
        {
            return default;
        }

        HalfEdgeID next = _halfEdges.Get(edge)->Next;
        HalfEdgeID firstOutside = _halfEdges.Get(next)->Next;
        HalfEdgeID lastOutside = _halfEdges.Get(edge)->Previous;
        float startDepth = 0f;
        float endDepth = 0f;
        float minDepth = float.PositiveInfinity;
        for (
            HalfEdgeID corner = firstOutside;
            corner != edge;
            corner = _halfEdges.Get(corner)->Next
        )
        {
            float depth = inward.Dot(basis * (GetVertexPosition(GetOrigin(corner)) - origin));
            if (!float.IsFinite(depth))
            {
                return default;
            }
            minDepth = MathF.Min(minDepth, depth);
            if (corner == firstOutside)
            {
                endDepth = depth;
            }
            if (corner == lastOutside)
            {
                startDepth = depth;
            }
        }
        return new BevelSide(startDepth, endDepth, minDepth);
    }

    private BevelRail[] InsertBevelRails(HalfEdgeID edge, BevelSide side, BevelOptions options)
    {
        BevelRail[] rails = new BevelRail[options.Steps + 1];
        rails[0] = new BevelRail(GetOrigin(edge), GetDestination(edge));
        float previousDistance = 0f;
        for (int index = 1; index < rails.Length; index++)
        {
            float distance = options.Width * ((float)index / options.Steps);
            float advance = distance - previousDistance;
            HalfEdge boundary = *_halfEdges.Get(edge);
            HalfEdgeID start = SplitEdge(
                boundary.Previous,
                1f - advance / (side.StartDepth - previousDistance)
            );
            HalfEdgeID end = SplitEdge(boundary.Next, advance / (side.EndDepth - previousDistance));
            rails[index] = new BevelRail(GetOrigin(start), GetOrigin(end));
            edge = SplitFace(boundary.Face, start, end);
            previousDistance = distance;
        }
        return rails;
    }

    private void AddEndpointProfile(
        List<(VertexID Vertex, Vector3 Position)> profile,
        BevelRail[] first,
        BevelRail[] second,
        BevelOptions options,
        bool atStart
    )
    {
        Vector3 crease = GetVertexPosition(atStart ? first[0].Start : first[0].End);
        Vector3 left = GetVertexPosition(atStart ? first[^1].Start : first[^1].End);
        Vector3 right = GetVertexPosition(atStart ? second[^1].End : second[^1].Start);
        for (int step = 1 - options.Steps; step < options.Steps; step++)
        {
            float t = (step + options.Steps) / (2f * options.Steps);
            bool onFirst = step <= 0;
            BevelRail rail = onFirst ? first[-step] : second[step];
            VertexID vertex = onFirst == atStart ? rail.Start : rail.End;
            Vector3 position = EvaluateBevelProfile(
                left,
                crease,
                right,
                GetVertexPosition(vertex),
                t,
                options.Shape
            );
            profile.Add((vertex, position));
        }
    }

    private static Vector3 EvaluateBevelProfile(
        Vector3 left,
        Vector3 crease,
        Vector3 right,
        Vector3 sharp,
        float t,
        float shape
    )
    {
        Vector3 flat = left.Lerp(right, t);
        // The crease is the control point of the rounded cross-section.
        Vector3 rounded = left.Lerp(crease, t).Lerp(crease.Lerp(right, t), t);
        return shape <= 0.5f
            ? flat.Lerp(rounded, 2f * shape)
            : rounded.Lerp(sharp, 2f * shape - 1f);
    }

    private readonly record struct BevelSide(float StartDepth, float EndDepth, float MinDepth);

    private readonly record struct BevelRail(VertexID Start, VertexID End);
}
