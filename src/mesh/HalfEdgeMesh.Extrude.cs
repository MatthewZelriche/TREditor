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
            Vector3 newStart = positions[start];
            Vector3 newEnd = positions[end];
            if (!CanExtrudeSide(GetVertexPosition(start), GetVertexPosition(end), newStart, newEnd))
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

    internal bool TryExtrudeFaces(
        ReadOnlySpan<ulong> faces,
        IReadOnlyDictionary<VertexID, Vector3> positions,
        Span<ulong> resultFaces
    )
    {
        Debug.Assert(_isRecording && (resultFaces.IsEmpty || faces.Length == resultFaces.Length));
        HashSet<FaceID> selected = new(faces.Length);
        foreach (ulong id in faces)
        {
            FaceID face = new(id);
            if (!_faces.Contains(face))
            {
                return false;
            }
            selected.Add(face);
        }

        List<HalfEdgeID> perimeter = [];
        foreach (ulong id in faces)
        {
            foreach (HalfEdgeID corner in HalfEdges(new FaceID(id)))
            {
                HalfEdge halfEdge = *_halfEdges.Get(corner);
                if (selected.Contains(GetFace(halfEdge.Twin)))
                {
                    continue;
                }

                VertexID start = halfEdge.Origin;
                VertexID end = GetOrigin(halfEdge.Twin);
                if (!CanExtrudeSide(
                    GetVertexPosition(start), GetVertexPosition(end), positions[start], positions[end]
                ))
                {
                    return false;
                }
                perimeter.Add(corner);
            }
        }

        // Each selected fan at a perimeter vertex needs its own cap vertex and wall edge.
        // Separate regions can meet at a vertex without sharing a cap vertex.
        Dictionary<HalfEdgeID, ExtrudedCorner> capCorners = [];
        HashSet<VertexID> perimeterVertices = [];
        foreach (HalfEdgeID boundary in perimeter)
        {
            VertexID original = GetOrigin(boundary);
            VertexID cap = AddVertex(positions[original]);
            HalfEdgeID up = _halfEdges.Add(new HalfEdge { Origin = original });
            HalfEdgeID down = _halfEdges.Add(new HalfEdge { Origin = cap, Twin = up });
            _halfEdges.GetMutable(up)->Twin = down;
            _vertices.GetMutable(original)->Outgoing = up;
            _vertices.GetMutable(cap)->Outgoing = down;
            perimeterVertices.Add(original);

            ExtrudedCorner vertex = new(cap, up, down);
            HalfEdgeID corner = boundary;
            do
            {
                capCorners.Add(corner, vertex);
                corner = _halfEdges.Get(_halfEdges.Get(corner)->Previous)->Twin;
            } while (selected.Contains(GetFace(corner)));
        }

        foreach (HalfEdgeID boundary in perimeter)
        {
            HalfEdge edge = *_halfEdges.Get(boundary);
            AddExtrusionWall(boundary, edge, capCorners[boundary], capCorners[edge.Next]);
        }
        foreach ((HalfEdgeID corner, ExtrudedCorner vertex) in capCorners)
        {
            _halfEdges.GetMutable(corner)->Origin = vertex.Vertex;
        }
        foreach ((VertexID vertex, Vector3 position) in positions)
        {
            if (!perimeterVertices.Contains(vertex))
            {
                SetVertexPosition(vertex, position);
            }
        }

        // The selected faces themselves become the cap, preserving their winding and UVs.
        if (!resultFaces.IsEmpty)
        {
            faces.CopyTo(resultFaces);
        }
        return true;
    }

    private readonly record struct ExtrudedCorner(VertexID Vertex, HalfEdgeID Up, HalfEdgeID Down);

    private void AddExtrusionWall(
        HalfEdgeID capEdge, HalfEdge edge, ExtrudedCorner start, ExtrudedCorner end
    )
    {
        VertexID originalEnd = GetOrigin(edge.Twin);
        Span<VertexID> vertices = [edge.Origin, originalEnd, end.Vertex, start.Vertex];
        Span<Vector2> uvs = stackalloc Vector2[4];
        bool generatedUVs = GeneratePlanarUVs(vertices, uvs);
        Debug.Assert(generatedUVs);

        FaceID wall = _faces.Add();
        HalfEdgeID bottom = _halfEdges.Add(new HalfEdge
        {
            Origin = edge.Origin,
            Twin = edge.Twin,
            UV = uvs[0],
        });
        HalfEdgeID top = _halfEdges.Add(new HalfEdge
        {
            Origin = end.Vertex,
            Twin = capEdge,
            UV = uvs[2],
        });
        _halfEdges.GetMutable(edge.Twin)->Twin = bottom;
        _halfEdges.GetMutable(capEdge)->Twin = top;
        _halfEdges.GetMutable(end.Up)->UV = uvs[1];
        _halfEdges.GetMutable(start.Down)->UV = uvs[3];
        SetFaceLoop(wall, [bottom, end.Up, top, start.Down]);
    }

    private static bool CanExtrudeSide(Vector3 start, Vector3 end, Vector3 newStart, Vector3 newEnd)
    {
        Vector3 startOffset = newStart - start;
        Vector3 endOffset = newEnd - end;
        Vector3 edge = end - start;
        Vector3 diagonal = newEnd - start;
        Vector3 area = edge.Cross(diagonal) + diagonal.Cross(startOffset);
        float areaScale = edge.Length() * MathF.Max(startOffset.Length(), endOffset.Length());
        return startOffset != Vector3.Zero
            && endOffset != Vector3.Zero
            && newEnd != newStart
            && area.Length() > 0.000001f * areaScale;
    }
}
