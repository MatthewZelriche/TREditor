using System;
using System.Diagnostics;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    // Returns a description of the first topology invariant this mesh violates, or null when the
    // mesh is consistent. Every handle reachable from a stored row is checked before it is followed.
    internal string? FindTopologyError()
    {
        ReadOnlySpan<HalfEdge> halfEdges = _halfEdges.AsReadOnlySpan();
        bool[] hasOutgoing = new bool[_vertices.SlotCount];
        for (int index = 0; index < halfEdges.Length; index++)
        {
            HalfEdgeID handle = _halfEdges.HandleAt(index);
            HalfEdge edge = halfEdges[index];
            if (
                !_vertices.Contains(edge.Origin)
                || !_halfEdges.Contains(edge.Twin)
                || !_halfEdges.Contains(edge.Previous)
                || !_halfEdges.Contains(edge.Next)
                || (edge.Face.IsValid && !_faces.Contains(edge.Face))
            )
            {
                return "half-edge contains a dangling handle";
            }
            hasOutgoing[edge.Origin.SlotIndex] = true;

            HalfEdge* twin = _halfEdges.Get(edge.Twin);
            HalfEdge* previous = _halfEdges.Get(edge.Previous);
            HalfEdge* next = _halfEdges.Get(edge.Next);
            Debug.Assert(twin is not null && previous is not null && next is not null);
            if (
                edge.Twin == handle
                || twin->Twin != handle
                || previous->Next != handle
                || next->Previous != handle
            )
            {
                return "half-edge links are not reciprocal";
            }
            if (next->Face != edge.Face || previous->Face != edge.Face)
            {
                return "half-edge cycle crosses a face boundary";
            }
        }

        bool[] onFaceBoundary = new bool[_halfEdges.SlotCount];
        ReadOnlySpan<Face> faces = _faces.AsReadOnlySpan();
        for (int index = 0; index < faces.Length; index++)
        {
            FaceID faceHandle = _faces.HandleAt(index);
            HalfEdgeID boundary = faces[index].Boundary;
            if (!_halfEdges.Contains(boundary))
            {
                return "face has a dangling boundary";
            }

            HalfEdgeID current = boundary;
            int edgeCount = 0;
            do
            {
                if (edgeCount++ >= halfEdges.Length)
                {
                    return "face boundary does not terminate";
                }
                HalfEdge* edge = _halfEdges.Get(current);
                Debug.Assert(edge is not null);
                if (edge->Face != faceHandle)
                {
                    return "face boundary references another face";
                }
                if (onFaceBoundary[current.SlotIndex])
                {
                    return "face boundaries overlap";
                }
                onFaceBoundary[current.SlotIndex] = true;
                current = edge->Next;
            } while (current != boundary);

            if (edgeCount < 3)
            {
                return "face has fewer than three half-edges";
            }
        }

        for (int index = 0; index < halfEdges.Length; index++)
        {
            if (
                halfEdges[index].Face.IsValid
                != onFaceBoundary[_halfEdges.HandleAt(index).SlotIndex]
            )
            {
                return "half-edge face is not reachable from its boundary";
            }
        }

        bool[] inVertexFan = new bool[_halfEdges.SlotCount];
        ReadOnlySpan<Vertex> vertices = _vertices.AsReadOnlySpan();
        for (int index = 0; index < vertices.Length; index++)
        {
            VertexID vertexHandle = _vertices.HandleAt(index);
            HalfEdgeID outgoing = vertices[index].Outgoing;
            if (!outgoing.IsValid)
            {
                if (hasOutgoing[vertexHandle.SlotIndex])
                {
                    return "non-isolated vertex has no outgoing half-edge";
                }
                continue;
            }

            HalfEdge* outgoingEdge = _halfEdges.Get(outgoing);
            if (outgoingEdge is null || outgoingEdge->Origin != vertexHandle)
            {
                return "vertex has an invalid outgoing half-edge";
            }

            HalfEdgeID current = outgoing;
            int edgeCount = 0;
            do
            {
                if (edgeCount++ >= halfEdges.Length)
                {
                    return "vertex fan does not terminate";
                }
                HalfEdge* edge = _halfEdges.Get(current);
                Debug.Assert(edge is not null);
                if (edge->Origin != vertexHandle || inVertexFan[current.SlotIndex])
                {
                    return "vertex fan is disconnected or overlapping";
                }
                inVertexFan[current.SlotIndex] = true;

                HalfEdge* twin = _halfEdges.Get(edge->Twin);
                Debug.Assert(twin is not null);
                current = twin->Next;
            } while (current != outgoing);
        }

        for (int index = 0; index < halfEdges.Length; index++)
        {
            if (!inVertexFan[_halfEdges.HandleAt(index).SlotIndex])
            {
                return "half-edge is not reachable from its vertex";
            }
        }

        return null;
    }
}
