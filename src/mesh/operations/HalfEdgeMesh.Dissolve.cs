using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh.Utils;
using ZeroAlloc.Collections;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private const float DissolveRelativeTolerance = 0.00001f;
    private const string InvalidDissolveOutline =
        "Each dissolved region must have one simple outline with at least three surviving corners.";

    public MeshPatch DissolveVertices(ReadOnlySpan<VertexID> vertices)
    {
        Debug.Assert(vertices.Length > 0);
        SortedSet<VertexID> selected = [];
        foreach (VertexID vertex in vertices)
        {
            if (!ContainsVertex(vertex))
            {
                throw new ArgumentException("A selected vertex no longer exists.");
            }
            selected.Add(vertex);
        }

        SortedSet<HalfEdgeID> removedEdges = [];
        SortedSet<FaceID> affectedFaces = [];
        HashSet<VertexID> survivingNeighbors = [];
        foreach (VertexID vertex in selected)
        {
            if (IsVertexIsolated(vertex))
            {
                throw new ArgumentException("Dissolve requires vertices on a surface.");
            }
            foreach (HalfEdgeID edge in HalfEdges(vertex))
            {
                HalfEdge data = *_halfEdges.Get(edge);
                HalfEdge twin = *_halfEdges.Get(data.Twin);
                if (!data.Face.IsValid && !twin.Face.IsValid)
                {
                    throw new ArgumentException("Dissolve requires vertices on a surface.");
                }
                if (!selected.Contains(twin.Origin))
                {
                    survivingNeighbors.Add(twin.Origin);
                }
                if (!removedEdges.Add(GetEdge(edge).First))
                {
                    continue;
                }
                if (data.Face.IsValid)
                {
                    affectedFaces.Add(data.Face);
                }
                if (twin.Face.IsValid)
                {
                    affectedFaces.Add(twin.Face);
                }
                if (
                    data.Face.IsValid
                    && twin.Face.IsValid
                    && (
                        !data.UV.IsEqualApprox(_halfEdges.Get(twin.Next)->UV)
                        || !twin.UV.IsEqualApprox(_halfEdges.Get(data.Next)->UV)
                    )
                )
                {
                    // The replacement polygon has one UV per corner, so removing this edge would
                    // discard the seam and change the texture mapping. Revisit remapping once we can
                    // preview the result on a textured mesh.
                    throw new ArgumentException(
                        "Dissolving this selection would remove a UV seam."
                    );
                }
            }
        }

        List<DissolvedFace> replacements = [];
        HashSet<FaceID> visited = [];
        HashSet<(VertexID, VertexID)> shortcuts = [];
        foreach (FaceID face in affectedFaces)
        {
            if (visited.Add(face))
            {
                replacements.Add(PlanDissolvedFace(face, selected, visited, shortcuts));
            }
        }

        using MeshRecording recording = BeginRecording();
        foreach (FaceID face in affectedFaces)
        {
            RemoveFace(face);
        }
        foreach (HalfEdgeID edge in removedEdges)
        {
            RemoveEdge(edge);
        }
        foreach (VertexID vertex in selected)
        {
            Debug.Assert(IsVertexIsolated(vertex));
            _vertices.Remove(vertex);
        }
        foreach (DissolvedFace face in replacements)
        {
            FaceID replacement = AddFace(face.Vertices, face.UVs);
            if (!replacement.IsValid)
            {
                throw new ArgumentException(
                    "The dissolved outline cannot join the surrounding mesh."
                );
            }
            SetFaceMaterialId(replacement, face.MaterialId);
        }
        foreach (VertexID vertex in survivingNeighbors)
        {
            if (IsVertexIsolated(vertex))
            {
                throw new ArgumentException(
                    "Dissolving this selection would leave another vertex isolated."
                );
            }
        }
        return recording.Commit();
    }

    private DissolvedFace PlanDissolvedFace(
        FaceID seed,
        SortedSet<VertexID> selected,
        HashSet<FaceID> visited,
        HashSet<(VertexID, VertexID)> shortcuts
    )
    {
        List<FaceID> region = [seed];
        uint materialId = GetFaceMaterialId(seed);
        Dictionary<VertexID, HalfEdgeID> outline = [];
        VertexID start = default;
        for (int index = 0; index < region.Count; index++)
        {
            FaceID face = region[index];
            if (GetFaceMaterialId(face) != materialId)
            {
                throw new ArgumentException(
                    "Dissolving this selection would remove a material boundary."
                );
            }

            foreach (HalfEdgeID edge in HalfEdges(face))
            {
                HalfEdge data = *_halfEdges.Get(edge);
                HalfEdge twin = *_halfEdges.Get(data.Twin);
                // Walk across spokes, retaining the exposed outline and any edges between survivors.
                if (
                    twin.Face.IsValid
                    && (selected.Contains(data.Origin) || selected.Contains(twin.Origin))
                )
                {
                    if (visited.Add(twin.Face))
                    {
                        region.Add(twin.Face);
                    }
                    continue;
                }
                if (!outline.TryAdd(data.Origin, edge))
                {
                    throw new ArgumentException(InvalidDissolveOutline);
                }
                if (
                    !selected.Contains(data.Origin)
                    && (!start.IsValid || data.Origin.CompareTo(start) < 0)
                )
                {
                    start = data.Origin;
                }
            }
        }

        List<VertexID> vertices = [];
        List<Vector2> uvs = [];
        List<VertexID> boundaryRun = [];
        VertexID current = start;
        VertexID previous = start;
        do
        {
            if (!outline.Remove(current, out HalfEdgeID edge))
            {
                throw new ArgumentException(InvalidDissolveOutline);
            }
            if (selected.Contains(current))
            {
                boundaryRun.Add(current);
            }
            else
            {
                ValidateDissolveBoundaryRun(previous, current, boundaryRun, shortcuts);
                vertices.Add(current);
                uvs.Add(_halfEdges.Get(edge)->UV);
                previous = current;
            }
            current = GetDestination(edge);
        } while (current != start);

        if (outline.Count != 0 || vertices.Count < 3)
        {
            throw new ArgumentException(InvalidDissolveOutline);
        }
        ValidateDissolveBoundaryRun(previous, start, boundaryRun, shortcuts);
        ValidateDissolvedFace(region, vertices);
        return new DissolvedFace([.. vertices], [.. uvs], materialId);
    }

    private void ValidateDissolveBoundaryRun(
        VertexID start,
        VertexID end,
        List<VertexID> run,
        HashSet<(VertexID, VertexID)> shortcuts
    )
    {
        if (run.Count == 0)
        {
            return;
        }

        Vector3 origin = GetVertexPosition(start);
        Vector3 direction = GetVertexPosition(end) - origin;
        float lengthSquared = direction.LengthSquared();
        float toleranceSquared =
            lengthSquared * DissolveRelativeTolerance * DissolveRelativeTolerance;
        float previous = 0f;
        foreach (VertexID vertex in run)
        {
            Vector3 offset = GetVertexPosition(vertex) - origin;
            float fraction = offset.Dot(direction) / lengthSquared;
            if (
                !(fraction > previous && fraction < 1f)
                || (offset - direction * fraction).LengthSquared() > toleranceSquared
            )
            {
                throw new ArgumentException("Only straight boundary segments can be dissolved.");
            }
            previous = fraction;
        }
        var key = start.CompareTo(end) < 0 ? (start, end) : (end, start);
        if (FindHalfEdge(start, end).IsValid || !shortcuts.Add(key))
        {
            throw new ArgumentException("Dissolving this selection would duplicate an edge.");
        }
        run.Clear();
    }

    private void ValidateDissolvedFace(List<FaceID> region, List<VertexID> vertices)
    {
        using PooledBuffer<Corner> corners = new(vertices.Count);
        Vector3 origin = GetVertexPosition(vertices[0]);
        float extentSquared = 0f;
        for (int index = 0; index < vertices.Count; index++)
        {
            Vector3 position = GetVertexPosition(vertices[index]);
            corners.Span[index] = new Corner(position, Vector2.Zero);
            extentSquared = Math.Max(extentSquared, position.DistanceSquaredTo(origin));
        }

        PooledList<int> polygon = new(vertices.Count);
        PooledList<int> triangles = new(3 * (vertices.Count - 2));
        Vector3 normal;
        try
        {
            if (!TryTriangulateCorners(corners.Span, ref polygon, ref triangles, out normal, out _))
            {
                throw new ArgumentException(InvalidDissolveOutline);
            }
        }
        finally
        {
            triangles.Dispose();
            polygon.Dispose();
        }

        // Triangulation alone can also succeed for some self-crossing outlines.
        ReadOnlySpan<Corner> projected = corners.Span;
        HashSet<Vector2> unique = [];
        for (int index = 0; index < projected.Length; index++)
        {
            Vector2 start = projected[index].Projected;
            Vector2 end = projected[(index + 1) % projected.Length].Projected;
            if (!unique.Add(start))
            {
                throw new ArgumentException(InvalidDissolveOutline);
            }
            for (int other = index + 1; other < projected.Length; other++)
            {
                Vector2 otherStart = projected[other].Projected;
                Vector2 otherEnd = projected[(other + 1) % projected.Length].Projected;
                if (GeometryMath.SegmentsConflict((start, end), (otherStart, otherEnd), 0f))
                {
                    throw new ArgumentException(InvalidDissolveOutline);
                }
            }
        }

        float tolerance = MathF.Sqrt(extentSquared) * DissolveRelativeTolerance;
        foreach (FaceID face in region)
        {
            if (GetFaceAreaNormal(face).Dot(normal) <= 0f)
            {
                throw new ArgumentException(
                    "Only flat, consistently oriented regions can be dissolved."
                );
            }
            foreach (HalfEdgeID edge in HalfEdges(face))
            {
                if (
                    MathF.Abs((GetVertexPosition(GetOrigin(edge)) - origin).Dot(normal)) > tolerance
                )
                {
                    throw new ArgumentException(
                        "Only flat, consistently oriented regions can be dissolved."
                    );
                }
            }
        }
    }

    private readonly record struct DissolvedFace(
        VertexID[] Vertices,
        Vector2[] UVs,
        uint MaterialId
    );
}
