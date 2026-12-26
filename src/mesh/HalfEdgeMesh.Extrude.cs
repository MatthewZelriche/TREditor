using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public HalfEdgeID GetBoundaryHalfEdge(HalfEdgeID id)
    {
        HalfEdge* edge = _halfEdges.Get(id);
        if (edge is null)
        {
            return default;
        }

        if (!edge->Face.IsValid)
        {
            return id;
        }

        return GetFace(edge->Twin).IsValid ? default : edge->Twin;
    }

    // The caller owns the recording so all selected meshes can be extruded together.
    internal bool TryExtrudeBoundaryEdges(
        ReadOnlySpan<ulong> edges,
        IReadOnlyDictionary<VertexID, Vector3> positions,
        Span<ulong> resultEdges
    )
    {
        Debug.Assert(_isRecording && (resultEdges.IsEmpty || edges.Length == resultEdges.Length));
        Dictionary<VertexID, VertexID> copies = new(positions.Count);
        Span<VertexID> corners = stackalloc VertexID[4];
        for (int index = 0; index < edges.Length; index++)
        {
            HalfEdgeID boundary = GetBoundaryHalfEdge(new HalfEdgeID(edges[index]));
            if (!boundary.IsValid)
            {
                return false;
            }

            VertexID start = GetOrigin(boundary);
            VertexID end = GetDestination(boundary);
            Vector3 startPosition = GetVertexPosition(start);
            Vector3 endPosition = GetVertexPosition(end);
            Vector3 newStart = positions[start];
            Vector3 newEnd = positions[end];
            Vector3 startOffset = newStart - startPosition;
            Vector3 endOffset = newEnd - endPosition;
            Vector3 edge = endPosition - startPosition;
            Vector3 diagonal = newEnd - startPosition;
            Vector3 area = edge.Cross(diagonal) + diagonal.Cross(startOffset);
            float areaScale = edge.Length() * MathF.Max(startOffset.Length(), endOffset.Length());
            if (
                startOffset == Vector3.Zero
                || endOffset == Vector3.Zero
                || newEnd == newStart
                || area.Length() <= 0.000001f * areaScale
            )
            {
                return false;
            }

            corners[0] = start;
            corners[1] = end;
            corners[2] = CopyVertex(end, newEnd);
            corners[3] = CopyVertex(start, newStart);
            FaceID face = AddFace(corners);
            if (!face.IsValid)
            {
                return false;
            }

            if (!resultEdges.IsEmpty)
            {
                HalfEdgeID outer = FindHalfEdge(corners[2], corners[3]);
                resultEdges[index] = GetEdge(outer).Id;
            }
        }

        return true;

        VertexID CopyVertex(VertexID source, Vector3 position)
        {
            if (!copies.TryGetValue(source, out VertexID copy))
            {
                copy = AddVertex(position);
                copies.Add(source, copy);
            }
            return copy;
        }
    }
}
