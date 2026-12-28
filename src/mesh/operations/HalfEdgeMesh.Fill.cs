using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh.Utils;
using ZeroAlloc.Collections;

namespace TREditor.Mesh;

internal readonly record struct BoundaryFill(HalfEdgeID[] Edges, Vector2[] UVs);

internal sealed unsafe partial class HalfEdgeMesh
{
    public List<BoundaryFill> FindBoundaryFills(ReadOnlySpan<ulong> selectedEdges)
    {
        List<BoundaryFill> fills = [];
        HashSet<HalfEdgeID> visited = [];
        foreach (ulong edgeId in selectedEdges)
        {
            HalfEdgeID first = GetBoundaryHalfEdge(new HalfEdgeID(edgeId));
            if (!first.IsValid || visited.Contains(first))
            {
                continue;
            }

            List<HalfEdgeID> edges = [];
            HalfEdgeID edge = first;
            do
            {
                edges.Add(edge);
                visited.Add(edge);
                edge = _halfEdges.Get(edge)->Next;
            } while (edge != first);

            if (TryPrepareBoundaryFill(edges, out BoundaryFill fill))
            {
                fills.Add(fill);
            }
        }
        return fills;
    }

    private bool TryPrepareBoundaryFill(List<HalfEdgeID> edges, out BoundaryFill fill)
    {
        fill = default;
        if (edges.Count < 3)
        {
            return false;
        }

        using PooledBuffer<VertexID> vertices = new(edges.Count);
        using PooledBuffer<Corner> corners = new(edges.Count);
        HashSet<VertexID> unique = new(edges.Count);
        for (int index = 0; index < edges.Count; index++)
        {
            VertexID vertex = GetOrigin(edges[index]);
            if (!unique.Add(vertex))
            {
                return false;
            }
            vertices.Span[index] = vertex;
            corners.Span[index] = new Corner(GetVertexPosition(vertex), Vector2.Zero);
        }

        PooledList<int> polygon = new(edges.Count);
        PooledList<int> triangles = new(3 * (edges.Count - 2));
        try
        {
            if (!TryTriangulateCorners(corners.Span, ref polygon, ref triangles, out _, out _))
            {
                return false;
            }
        }
        finally
        {
            triangles.Dispose();
            polygon.Dispose();
        }

        Vector2[] uvs = new Vector2[edges.Count];
        bool generatedUVs = GeneratePlanarUVs(vertices.Span, uvs);
        Debug.Assert(generatedUVs);
        fill = new BoundaryFill(edges.ToArray(), uvs);
        return true;
    }

    public MeshPatch FillBoundaries(IReadOnlyList<BoundaryFill> fills)
    {
        Debug.Assert(fills.Count > 0);
        using MeshRecording recording = BeginRecording();
        foreach (BoundaryFill fill in fills)
        {
            for (int index = 0; index < fill.Edges.Length; index++)
            {
                HalfEdge* edge = _halfEdges.GetMutable(fill.Edges[index]);
                Debug.Assert(edge is not null && !edge->Face.IsValid);
                edge->UV = fill.UVs[index];
            }
            SetFaceLoop(_faces.Add(), fill.Edges);
        }
        return recording.Commit();
    }
}
