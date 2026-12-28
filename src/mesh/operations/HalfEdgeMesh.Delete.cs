using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public MeshPatch DeleteVertices(ReadOnlySpan<VertexID> vertices)
    {
        HashSet<HalfEdgeID> edges = [];
        foreach (VertexID vertex in vertices)
        {
            foreach (HalfEdgeID halfEdge in HalfEdges(vertex))
            {
                edges.Add(GetEdge(halfEdge).First);
            }
        }
        return DeleteEdgesAndVertices(edges, vertices);
    }

    public MeshPatch DeleteEdges(IEnumerable<HalfEdgeID> halfEdges)
    {
        HashSet<HalfEdgeID> edges = [];
        foreach (HalfEdgeID halfEdge in halfEdges)
        {
            edges.Add(GetEdge(halfEdge).First);
        }
        return DeleteEdgesAndVertices(edges, []);
    }

    public MeshPatch DeleteFaces(IEnumerable<FaceID> faces)
    {
        using MeshRecording recording = BeginRecording();
        foreach (FaceID face in faces)
        {
            RemoveFace(face);
        }
        return recording.Commit();
    }

    private MeshPatch DeleteEdgesAndVertices(
        HashSet<HalfEdgeID> edges,
        ReadOnlySpan<VertexID> vertices
    )
    {
        using MeshRecording recording = BeginRecording();
        foreach (HalfEdgeID edge in edges)
        {
            HalfEdge halfEdge = *_halfEdges.Get(edge);
            if (halfEdge.Face.IsValid)
            {
                RemoveFace(halfEdge.Face);
            }
            FaceID twinFace = GetFace(halfEdge.Twin);
            if (twinFace.IsValid)
            {
                RemoveFace(twinFace);
            }
            RemoveEdge(edge);
        }
        foreach (VertexID vertex in vertices)
        {
            Debug.Assert(IsVertexIsolated(vertex));
            _vertices.Remove(vertex);
        }
        return recording.Commit();
    }

    private void RemoveFace(FaceID face)
    {
        HalfEdgeID first = _faces.Get(face)->Boundary;
        HalfEdgeID edge = first;
        do
        {
            HalfEdge* data = _halfEdges.GetMutable(edge);
            data->Face = default;
            edge = data->Next;
        } while (edge != first);
        _faces.Remove(face);
    }

    private void RemoveEdge(HalfEdgeID edge)
    {
        HalfEdge first = *_halfEdges.Get(edge);
        HalfEdge second = *_halfEdges.Get(first.Twin);
        Debug.Assert(!first.Face.IsValid && !second.Face.IsValid);

        // Join the boundary at each endpoint, skipping endpoints that become isolated.
        Splice(edge, first.Origin, first.Previous, second.Next);
        Splice(first.Twin, second.Origin, second.Previous, first.Next);
        _halfEdges.Remove(edge);
        _halfEdges.Remove(first.Twin);

        void Splice(HalfEdgeID outgoing, VertexID vertex, HalfEdgeID previous, HalfEdgeID next)
        {
            if (next != outgoing)
            {
                LinkHalfEdges(previous, next);
            }
            if (_vertices.Get(vertex)->Outgoing == outgoing)
            {
                _vertices.GetMutable(vertex)->Outgoing = next == outgoing ? default : next;
            }
        }
    }
}
