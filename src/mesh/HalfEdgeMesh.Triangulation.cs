using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

// TODO: This *definitely* needs to be optimized. There are way too many list allocations here
internal sealed unsafe partial class HalfEdgeMesh
{
    public TriangulatedMesh Triangulate()
    {
        int cornerCapacity = _halfEdges.Count;
        int indexCapacity = 0;
        if (_halfEdges.Count >= _faces.Count * 2)
        {
            indexCapacity = checked((_halfEdges.Count - (_faces.Count * 2)) * 3);
        }

        List<Vector3> vertices = new(cornerCapacity);
        List<Vector3> normals = new(cornerCapacity);
        List<Vector2> uvs = new(cornerCapacity);
        List<int> indices = new(indexCapacity);

        List<Corner> corners = [];
        List<int> polygon = [];
        List<int> triangles = [];
        for (int faceIndex = 0; faceIndex < _faces.Count; faceIndex++)
        {
            FaceID face = _faces.HandleAt(faceIndex);
            corners.Clear();
            foreach (HalfEdgeID edgeID in HalfEdges(face))
            {
                HalfEdge* edge = _halfEdges.Get(edgeID);
                Debug.Assert(edge is not null);
                Vertex* vertex = _vertices.Get(edge->Origin);
                Debug.Assert(vertex is not null);
                corners.Add(new Corner(vertex->Position, edge->UV));
            }
            Debug.Assert(corners.Count >= 3);

            Span<Corner> faceCorners = CollectionsMarshal.AsSpan(corners);
            Vector3 normal = CalculateNormal(faceCorners);
            if (normal.IsZeroApprox())
            {
                continue;
            }

            Project(faceCorners, normal);
            double area = SignedArea(faceCorners);
            double epsilon = AreaEpsilon(faceCorners);
            if (Math.Abs(area) <= epsilon)
            {
                continue;
            }

            double orientation = area > 0d ? 1d : -1d;
            bool convex = IsConvex(faceCorners, orientation, epsilon);
            if (
                !convex
                && !TriangulateConcave(faceCorners, orientation, epsilon, polygon, triangles)
            )
            {
                continue;
            }

            AppendFace(vertices, normals, uvs, indices, faceCorners, normal, convex, triangles);
        }

        return new TriangulatedMesh([.. vertices], [.. normals], [.. uvs], [.. indices]);
    }

    private static Vector3 CalculateNormal(ReadOnlySpan<Corner> corners)
    {
        Vector3 normal = default;
        for (int index = 0; index < corners.Length; index++)
        {
            GeometryMath.AccumulateNewellNormal(
                ref normal,
                corners[index].Position,
                corners[(index + 1) % corners.Length].Position
            );
        }
        return normal.Normalized();
    }

    private static void Project(Span<Corner> corners, Vector3 normal)
    {
        Vector3.Axis droppedAxis = normal.Abs().MaxAxisIndex();
        foreach (ref Corner corner in corners)
        {
            corner.Projected = GeometryMath.ProjectToPlane(
                corner.Position,
                droppedAxis,
                ProjectionOrder.OrientationPreserving
            );
        }
    }

    private static double SignedArea(ReadOnlySpan<Corner> corners)
    {
        double area = 0d;
        for (int index = 0; index < corners.Length; index++)
        {
            area += GeometryMath.Cross(
                corners[index].Projected,
                corners[(index + 1) % corners.Length].Projected
            );
        }
        return area;
    }

    private static double AreaEpsilon(ReadOnlySpan<Corner> corners)
    {
        double extent = 1d;
        foreach (Corner corner in corners)
        {
            extent = Math.Max(extent, Math.Abs((double)corner.Projected.X));
            extent = Math.Max(extent, Math.Abs((double)corner.Projected.Y));
        }
        return extent * extent * 1e-12;
    }

    private static bool IsConvex(ReadOnlySpan<Corner> corners, double orientation, double epsilon)
    {
        for (int index = 0; index < corners.Length; index++)
        {
            Vector2 previous = corners[(index + corners.Length - 1) % corners.Length].Projected;
            Vector2 current = corners[index].Projected;
            Vector2 next = corners[(index + 1) % corners.Length].Projected;
            if (GeometryMath.Cross(previous, current, next) * orientation < -epsilon)
            {
                return false;
            }
        }
        return true;
    }

    private static bool TriangulateConcave(
        ReadOnlySpan<Corner> corners,
        double orientation,
        double epsilon,
        List<int> polygon,
        List<int> triangles
    )
    {
        polygon.Clear();
        polygon.EnsureCapacity(corners.Length);
        for (int index = 0; index < corners.Length; index++)
        {
            polygon.Add(index);
        }

        triangles.Clear();
        triangles.EnsureCapacity(checked((corners.Length - 2) * 3));
        while (polygon.Count > 3)
        {
            bool foundEar = false;
            for (int index = 0; index < polygon.Count; index++)
            {
                int previous = polygon[(index + polygon.Count - 1) % polygon.Count];
                int current = polygon[index];
                int next = polygon[(index + 1) % polygon.Count];
                Vector2 a = corners[previous].Projected;
                Vector2 b = corners[current].Projected;
                Vector2 c = corners[next].Projected;
                if (GeometryMath.Cross(a, b, c) * orientation <= epsilon)
                {
                    continue;
                }

                bool containsVertex = false;
                foreach (int candidate in polygon)
                {
                    if (candidate == previous || candidate == current || candidate == next)
                    {
                        continue;
                    }
                    if (
                        GeometryMath.PointInTriangle(
                            corners[candidate].Projected,
                            a,
                            b,
                            c,
                            orientation,
                            epsilon
                        )
                    )
                    {
                        containsVertex = true;
                        break;
                    }
                }
                if (containsVertex)
                {
                    continue;
                }

                triangles.Add(previous);
                triangles.Add(current);
                triangles.Add(next);
                polygon.RemoveAt(index);
                foundEar = true;
                break;
            }

            if (!foundEar)
            {
                return false;
            }
        }

        triangles.Add(polygon[0]);
        triangles.Add(polygon[1]);
        triangles.Add(polygon[2]);
        return true;
    }

    private static void AppendFace(
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs,
        List<int> indices,
        ReadOnlySpan<Corner> corners,
        Vector3 normal,
        bool convex,
        List<int> triangles
    )
    {
        int baseIndex = vertices.Count;
        foreach (Corner corner in corners)
        {
            vertices.Add(corner.Position);
            normals.Add(normal);
            uvs.Add(corner.UV);
        }

        // Godot considers clockwise triangles front-facing, opposite the winding
        // used to calculate the face's outward right-hand normal.
        if (convex)
        {
            for (int index = 1; index + 1 < corners.Length; index++)
            {
                indices.Add(baseIndex);
                indices.Add(baseIndex + index + 1);
                indices.Add(baseIndex + index);
            }
            return;
        }

        for (int index = 0; index < triangles.Count; index += 3)
        {
            indices.Add(baseIndex + triangles[index]);
            indices.Add(baseIndex + triangles[index + 2]);
            indices.Add(baseIndex + triangles[index + 1]);
        }
    }

    private struct Corner(Vector3 position, Vector2 uv)
    {
        public Vector3 Position = position;
        public Vector2 UV = uv;
        public Vector2 Projected;
    }
}
