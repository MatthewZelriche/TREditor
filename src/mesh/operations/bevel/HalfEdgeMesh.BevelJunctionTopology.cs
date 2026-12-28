using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh.Utils;
using ZeroAlloc.Collections;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    private sealed partial class ConnectedBevel
    {
        private sealed partial class JunctionEdit
        {
            private bool Validate()
            {
                HashSet<DirectedEdge> directed = [];
                foreach (PlannedFace face in _faces)
                {
                    for (int index = 0; index < face.Loop.Length; index++)
                    {
                        DirectedEdge edge = EdgeAt(face, index);
                        if (edge.From == edge.To || !directed.Add(edge))
                        {
                            return false;
                        }
                    }
                }
                foreach (DirectedEdge edge in _selected.Values)
                {
                    if (!directed.Contains(edge) || !directed.Contains(edge.Reversed))
                    {
                        return false;
                    }
                }

                HashSet<FaceID> rewritten = [];
                foreach (BevelFace face in geometry._faces)
                {
                    rewritten.Add(face.Id);
                }
                HashSet<DirectedEdge> boundary = [];
                foreach (BevelFace face in geometry._faces)
                {
                    foreach (BevelCorner corner in face.Corners)
                    {
                        HalfEdgeID twin = Mesh._halfEdges.Get(corner.Edge)->Twin;
                        if (rewritten.Contains(Mesh.GetFace(twin)))
                        {
                            continue;
                        }
                        Sample first = new(Original(corner.Original), corner.UV);
                        Sample last = new(Original(Mesh.GetDestination(corner.Edge)), default);
                        List<Sample> path = [first];
                        AppendCuts(path, corner.Edge, first.Vertex, last.Vertex);
                        path.Add(last);
                        for (int index = 1; index < path.Count; index++)
                        {
                            DirectedEdge edge = new(path[index - 1].Vertex, path[index].Vertex);
                            if (!directed.Contains(edge) || directed.Contains(edge.Reversed))
                            {
                                return false;
                            }
                            boundary.Add(edge);
                        }
                    }
                }
                foreach (DirectedEdge edge in directed)
                {
                    if (!boundary.Contains(edge) && !directed.Contains(edge.Reversed))
                    {
                        return false;
                    }
                }
                return ValidateFaces();
            }

            private static DirectedEdge EdgeAt(PlannedFace face, int index) =>
                new(face.Loop[index].Vertex, face.Loop[(index + 1) % face.Loop.Length].Vertex);

            private static bool QuadFitsSweep(Sample[] loop)
            {
                for (int half = 0; half < 2; half++)
                {
                    float start = half * 0.5f;
                    var (a0, b0) = NormalsAt(start);
                    var (a1, b1) = NormalsAt(start + 0.5f);
                    var (am, bm) = NormalsAt(start + 0.25f);
                    Vector3 axis = a0 + b0 + a1 + b1;
                    if (
                        !PositiveThroughout(a0.Dot(axis), am.Dot(axis), a1.Dot(axis))
                        || !PositiveThroughout(b0.Dot(axis), bm.Dot(axis), b1.Dot(axis))
                    )
                    {
                        return false;
                    }
                }
                return true;

                (Vector3 First, Vector3 Second) NormalsAt(float shape)
                {
                    Vector3 a = loop[0].Vertex.Positions.At(shape);
                    Vector3 b = loop[1].Vertex.Positions.At(shape) - a;
                    Vector3 c = loop[2].Vertex.Positions.At(shape) - a;
                    Vector3 d = loop[3].Vertex.Positions.At(shape) - a;
                    return (b.Cross(c), c.Cross(d));
                }

                // Each position is affine on a half of the sweep, so projected area is quadratic.
                static bool PositiveThroughout(double start, double middle, double end)
                {
                    if (start <= 0d || end <= 0d)
                    {
                        return false;
                    }
                    double quadratic = 2d * (start + end - 2d * middle);
                    double linear = end - start - quadratic;
                    if (quadratic <= 0d || linear >= 0d || linear <= -2d * quadratic)
                    {
                        return true;
                    }
                    return start - linear * linear / (4d * quadratic) > 0d;
                }
            }

            private bool ValidateFaces()
            {
                PooledList<Corner> corners = new();
                PooledList<int> polygon = new();
                PooledList<int> triangles = new();
                List<MeshTriangle> surface = [];
                try
                {
                    foreach (PlannedFace face in _faces)
                    {
                        corners.Clear();
                        foreach (Sample sample in face.Loop)
                        {
                            Vector3 point = sample.Vertex.Positions.At(options.Shape);
                            if (!point.IsFinite())
                            {
                                return false;
                            }
                            corners.Add(new Corner(point, sample.UV));
                        }
                        if (
                            corners.Count < 3
                            || !TryTriangulateCorners(
                                corners.AsSpan(),
                                ref polygon,
                                ref triangles,
                                out Vector3 normal,
                                out bool fan
                            )
                        )
                        {
                            return false;
                        }
                        if (fan)
                        {
                            for (int index = 1; index + 1 < corners.Count; index++)
                            {
                                if (
                                    !AddTriangle(
                                        0,
                                        index,
                                        index + 1,
                                        normal,
                                        corners.AsReadOnlySpan(),
                                        surface
                                    )
                                )
                                {
                                    return false;
                                }
                            }
                        }
                        else
                        {
                            for (int index = 0; index < triangles.Count; index += 3)
                            {
                                if (
                                    !AddTriangle(
                                        triangles[index],
                                        triangles[index + 1],
                                        triangles[index + 2],
                                        normal,
                                        corners.AsReadOnlySpan(),
                                        surface
                                    )
                                )
                                {
                                    return false;
                                }
                            }
                        }
                    }
                    return surface.Count == 0 || !new MeshTriangleTree([.. surface]).HasOverlap();
                }
                finally
                {
                    triangles.Dispose();
                    polygon.Dispose();
                    corners.Dispose();
                }
            }

            private bool AddTriangle(
                int a,
                int b,
                int c,
                Vector3 normal,
                ReadOnlySpan<Corner> corners,
                List<MeshTriangle> surface
            )
            {
                Vector3 p = corners[a].Position;
                Vector3 q = corners[b].Position;
                Vector3 r = corners[c].Position;
                Vector3 cross = (q - p).Cross(r - p);
                if (!(cross.Dot(normal) > 0f))
                {
                    return false;
                }
                // The sharp partition has already been checked in the original face planes.
                if (options.Shape < 1f)
                {
                    surface.Add(new MeshTriangle(p, q, r, cross.Normalized()));
                }
                return true;
            }

            public void Write()
            {
                foreach ((HalfEdgeID edge, List<Cut> cuts) in _supports)
                {
                    HalfEdgeID tail = edge;
                    double previous = 0d;
                    foreach (Cut cut in cuts)
                    {
                        tail = Mesh.SplitEdge(
                            tail,
                            (float)((cut.Fraction - previous) / (1d - previous))
                        );
                        cut.Vertex.Id = Mesh.GetOrigin(tail);
                        previous = cut.Fraction;
                    }
                }
                foreach (PlannedVertex vertex in _vertices)
                {
                    Vector3 position = vertex.Positions.At(options.Shape);
                    if (vertex.Id.IsValid)
                    {
                        Mesh.SetVertexPosition(vertex.Id, position);
                    }
                    else
                    {
                        vertex.Id = Mesh.AddVertex(position);
                    }
                }
                foreach (PlannedVertex vertex in _originals.Values)
                {
                    Vector3 position = vertex.Positions.At(options.Shape);
                    if (position != vertex.Positions.Sharp)
                    {
                        Mesh.SetVertexPosition(vertex.Id, position);
                    }
                }

                Dictionary<(VertexID From, VertexID To), HalfEdgeID> edges = [];
                foreach (BevelFace face in geometry._faces)
                {
                    foreach (HalfEdgeID id in Mesh.HalfEdges(face.Id))
                    {
                        HalfEdge half = *Mesh._halfEdges.Get(id);
                        HalfEdgeID canonical = Mesh.GetEdge(id).First;
                        if (_selected.TryGetValue(canonical, out DirectedEdge center))
                        {
                            DirectedEdge edge = id == canonical ? center : center.Reversed;
                            edges.Add((edge.From.Id, edge.To.Id), id);
                        }
                        else
                        {
                            edges.Add((half.Origin, Mesh.GetOrigin(half.Twin)), id);
                        }
                    }
                }

                foreach (PlannedFace face in _faces)
                {
                    FaceID id = face.ReuseSource
                        ? face.Source
                        : Mesh._faces.Add(
                            new Face { MaterialId = Mesh.GetFaceMaterialId(face.Source) }
                        );
                    HalfEdgeID first = default;
                    HalfEdgeID previous = default;
                    for (int index = 0; index < face.Loop.Length; index++)
                    {
                        DirectedEdge side = EdgeAt(face, index);
                        VertexID from = side.From.Id;
                        VertexID to = side.To.Id;
                        if (!edges.TryGetValue((from, to), out HalfEdgeID edge))
                        {
                            edge = Mesh._halfEdges.Add();
                            HalfEdgeID twin = Mesh._halfEdges.Add(new HalfEdge { Twin = edge });
                            Mesh._halfEdges.GetMutable(edge)->Twin = twin;
                            edges.Add((from, to), edge);
                            edges.Add((to, from), twin);
                        }
                        HalfEdge* half = Mesh._halfEdges.GetMutable(edge);
                        half->Origin = from;
                        half->Face = id;
                        half->UV = face.Loop[index].UV;
                        Mesh._vertices.GetMutable(from)->Outgoing = edge;
                        if (previous.IsValid)
                        {
                            Mesh.LinkHalfEdges(previous, edge);
                        }
                        else
                        {
                            first = edge;
                        }
                        previous = edge;
                    }
                    Mesh.LinkHalfEdges(previous, first);
                    Mesh._faces.GetMutable(id)->Boundary = first;
                }
            }
        }
    }
}
