using System;
using System.Diagnostics;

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

    private HalfEdgeID FindHalfEdge(VertexID origin, VertexID destination)
    {
        foreach (HalfEdgeID halfEdgeID in HalfEdges(origin))
        {
            HalfEdge* halfEdge = _halfEdges.Get(halfEdgeID);
            Debug.Assert(halfEdge is not null);
            HalfEdge* twin = _halfEdges.Get(halfEdge->Twin);
            Debug.Assert(twin is not null);

            if (twin->Origin == destination)
            {
                return halfEdgeID;
            }
        }

        return default;
    }

    private void LinkHalfEdges(HalfEdgeID previous, HalfEdgeID next)
    {
        HalfEdge* previousData = _halfEdges.GetMutable(previous);
        HalfEdge* nextData = _halfEdges.GetMutable(next);
        Debug.Assert(previousData is not null && nextData is not null);
        previousData->Next = next;
        nextData->Previous = previous;
    }

    private void SetFaceLoop(FaceID face, ReadOnlySpan<HalfEdgeID> edges)
    {
        Debug.Assert(edges.Length >= 3);
        for (int index = 0; index < edges.Length; index++)
        {
            HalfEdge* edge = _halfEdges.GetMutable(edges[index]);
            Debug.Assert(edge is not null);
            edge->Previous = edges[(index + edges.Length - 1) % edges.Length];
            edge->Next = edges[(index + 1) % edges.Length];
            edge->Face = face;
        }

        Face* faceData = _faces.GetMutable(face);
        Debug.Assert(faceData is not null);
        faceData->Boundary = edges[0];
    }

    // Splits face into two, returning the newly created half-edge from the
    // origin of first to the origin of second.
    private HalfEdgeID SplitFace(FaceID face, HalfEdgeID first, HalfEdgeID second)
    {
        HalfEdge firstCorner = *_halfEdges.Get(first);
        HalfEdge secondCorner = *_halfEdges.Get(second);
        Debug.Assert(!FindHalfEdge(firstCorner.Origin, secondCorner.Origin).IsValid);

        FaceID newFace = _faces.Add(
            new Face { Boundary = second, MaterialId = GetFaceMaterialId(face) }
        );
        HalfEdgeID firstToSecond = _halfEdges.Add();
        HalfEdgeID secondToFirst = _halfEdges.Add(
            new HalfEdge
            {
                Origin = secondCorner.Origin,
                Twin = firstToSecond,
                Face = face,
                UV = secondCorner.UV,
            }
        );
        *_halfEdges.GetMutable(firstToSecond) = new HalfEdge
        {
            Origin = firstCorner.Origin,
            Twin = secondToFirst,
            Face = newFace,
            UV = firstCorner.UV,
        };

        for (HalfEdgeID corner = second; corner != first; corner = _halfEdges.Get(corner)->Next)
        {
            _halfEdges.GetMutable(corner)->Face = newFace;
        }

        LinkHalfEdges(firstCorner.Previous, firstToSecond);
        LinkHalfEdges(firstToSecond, second);
        LinkHalfEdges(secondCorner.Previous, secondToFirst);
        LinkHalfEdges(secondToFirst, first);
        _faces.GetMutable(face)->Boundary = first;
        return firstToSecond;
    }

    // Inserts a new vertex at fraction along edgeId, measured from its origin vertex.
    // Returns the new half-edge from the inserted vertex to the original destination vertex.
    private HalfEdgeID SplitEdge(HalfEdgeID edgeId, float fraction)
    {
        HalfEdge edge = *_halfEdges.Get(edgeId);
        HalfEdge twin = *_halfEdges.Get(edge.Twin);
        VertexID vertex = AddVertex(
            GetVertexPosition(edge.Origin).Lerp(GetVertexPosition(twin.Origin), fraction)
        );
        HalfEdgeID tail = _halfEdges.Add(
            new HalfEdge
            {
                Origin = vertex,
                Twin = edge.Twin,
                Face = edge.Face,
                UV = edge.UV.Lerp(_halfEdges.Get(edge.Next)->UV, fraction),
            }
        );
        HalfEdgeID twinTail = _halfEdges.Add(
            new HalfEdge
            {
                Origin = vertex,
                Twin = edgeId,
                Face = twin.Face,
                UV = twin.UV.Lerp(_halfEdges.Get(twin.Next)->UV, 1f - fraction),
            }
        );

        _vertices.GetMutable(vertex)->Outgoing = tail;
        _halfEdges.GetMutable(edgeId)->Twin = twinTail;
        _halfEdges.GetMutable(edge.Twin)->Twin = tail;
        LinkHalfEdges(edgeId, tail);
        LinkHalfEdges(tail, edge.Next);
        LinkHalfEdges(edge.Twin, twinTail);
        LinkHalfEdges(twinTail, twin.Next);
        return tail;
    }
}
