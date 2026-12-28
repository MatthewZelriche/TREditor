using System;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public MeshPatch FlipNormals()
    {
        using PooledBuffer<(VertexID Origin, Vector2 UV)> corners = new(_halfEdges.Count);
        using MeshRecording recording = BeginRecording();

        for (int index = 0; index < _vertices.Count; index++)
        {
            VertexID id = _vertices.HandleAt(index);
            HalfEdgeID outgoing = _vertices.Get(id)->Outgoing;
            if (outgoing.IsValid)
            {
                _vertices.GetMutable(id)->Outgoing = _halfEdges.Get(outgoing)->Twin;
            }
        }

        // Keep the same first corner for triangulation after reversing the face loop.
        foreach (ref Face face in _faces.AsSpanMutable())
        {
            face.Boundary = _halfEdges.Get(face.Boundary)->Previous;
        }

        // Each reversed edge starts at the old next corner, including in boundary loops.
        Span<HalfEdge> edges = _halfEdges.AsSpanMutable();
        for (int index = 0; index < edges.Length; index++)
        {
            HalfEdge* next = _halfEdges.Get(edges[index].Next);
            corners.Span[index] = (next->Origin, next->UV);
        }

        for (int index = 0; index < edges.Length; index++)
        {
            ref HalfEdge edge = ref edges[index];
            (edge.Origin, edge.UV) = corners.Span[index];
            (edge.Next, edge.Previous) = (edge.Previous, edge.Next);
        }

        return recording.Commit();
    }
}
