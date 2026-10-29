using System.Diagnostics;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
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
}
