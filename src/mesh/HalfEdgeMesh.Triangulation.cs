using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh.Utils;
using ZeroAlloc.Collections;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public TriangulatedMesh Triangulate()
    {
        int indexCapacity = 0;
        if (_halfEdges.Count >= _faces.Count * 2)
        {
            indexCapacity = checked((_halfEdges.Count - (_faces.Count * 2)) * 3);
        }

        TriangulationBuffers buffers = CreateTriangulationBuffers(
            _halfEdges.Count,
            indexCapacity
        );
        try
        {
            for (int faceIndex = 0; faceIndex < _faces.Count; faceIndex++)
            {
                TriangulateFace(_faces.HandleAt(faceIndex), ref buffers);
            }
            return BuildTriangulatedMesh(ref buffers);
        }
        finally
        {
            DisposeTriangulationBuffers(ref buffers);
        }
    }

    public TriangulatedMesh Triangulate(FaceID face)
    {
        int cornerCapacity = 0;
        foreach (HalfEdgeID _ in HalfEdges(face))
        {
            cornerCapacity++;
        }
        int indexCapacity = Math.Max(0, checked((cornerCapacity - 2) * 3));

        TriangulationBuffers buffers = CreateTriangulationBuffers(
            cornerCapacity,
            indexCapacity
        );
        try
        {
            TriangulateFace(face, ref buffers);
            return BuildTriangulatedMesh(ref buffers);
        }
        finally
        {
            DisposeTriangulationBuffers(ref buffers);
        }
    }

    private void TriangulateFace(FaceID face, ref TriangulationBuffers buffers)
    {
        buffers.Corners.Clear();
        foreach (HalfEdgeID edgeID in HalfEdges(face))
        {
            HalfEdge* edge = _halfEdges.Get(edgeID);
            Debug.Assert(edge is not null);
            Vertex* vertex = _vertices.Get(edge->Origin);
            Debug.Assert(vertex is not null);
            buffers.Corners.Add(new Corner(vertex->Position, edge->UV));
        }
        Debug.Assert(buffers.Corners.Count == 0 || buffers.Corners.Count >= 3);

        Span<Corner> faceCorners = buffers.Corners.AsSpan();
        Vector3 normal = CalculateNormal(faceCorners);
        if (normal.IsZeroApprox())
        {
            return;
        }

        Project(faceCorners, normal);
        double area = SignedArea(faceCorners);
        double epsilon = AreaEpsilon(faceCorners);
        if (Math.Abs(area) <= epsilon)
        {
            return;
        }

        double orientation = area > 0d ? 1d : -1d;
        bool convex = IsConvex(faceCorners, orientation, epsilon);
        if (
            !convex
            && !TriangulateConcave(
                faceCorners,
                orientation,
                epsilon,
                ref buffers.Polygon,
                ref buffers.Triangles
            )
        )
        {
            return;
        }

        AppendFace(
            ref buffers.Vertices,
            ref buffers.Normals,
            ref buffers.UVs,
            ref buffers.Indices,
            ref buffers.TriangleFaceIds,
            faceCorners,
            normal,
            convex,
            buffers.Triangles.AsReadOnlySpan(),
            face.Value
        );
    }

    private static TriangulationBuffers CreateTriangulationBuffers(
        int cornerCapacity,
        int indexCapacity
    )
    {
        return new TriangulationBuffers(cornerCapacity, indexCapacity);
    }

    private static void DisposeTriangulationBuffers(ref TriangulationBuffers buffers)
    {
        buffers.Triangles.Dispose();
        buffers.Polygon.Dispose();
        buffers.Corners.Dispose();
        buffers.Indices.Dispose();
        buffers.UVs.Dispose();
        buffers.Normals.Dispose();
        buffers.Vertices.Dispose();
        buffers.TriangleFaceIds.Dispose();
    }

    private static TriangulatedMesh BuildTriangulatedMesh(ref TriangulationBuffers buffers)
    {
        return new TriangulatedMesh(
            buffers.Vertices.ToArray(),
            buffers.Normals.ToArray(),
            buffers.UVs.ToArray(),
            buffers.Indices.ToArray(),
            buffers.TriangleFaceIds.ToArray()
        );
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
        ref PooledList<int> polygon,
        ref PooledList<int> triangles
    )
    {
        polygon.Clear();
        for (int index = 0; index < corners.Length; index++)
        {
            polygon.Add(index);
        }

        triangles.Clear();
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
                foreach (int candidate in polygon.AsReadOnlySpan())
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
        ref PooledList<Vector3> vertices,
        ref PooledList<Vector3> normals,
        ref PooledList<Vector2> uvs,
        ref PooledList<int> indices,
        ref PooledList<ulong> triangleFaceIds,
        ReadOnlySpan<Corner> corners,
        Vector3 normal,
        bool convex,
        ReadOnlySpan<int> triangles,
        ulong faceId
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
                triangleFaceIds.Add(faceId);
            }
            return;
        }

        for (int index = 0; index < triangles.Length; index += 3)
        {
            indices.Add(baseIndex + triangles[index]);
            indices.Add(baseIndex + triangles[index + 2]);
            indices.Add(baseIndex + triangles[index + 1]);
            triangleFaceIds.Add(faceId);
        }
    }

    private struct Corner(Vector3 position, Vector2 uv)
    {
        public Vector3 Position = position;
        public Vector2 UV = uv;
        public Vector2 Projected;
    }

    private ref struct TriangulationBuffers(int cornerCapacity, int indexCapacity)
    {
        public PooledList<Vector3> Vertices = new(cornerCapacity);
        public PooledList<Vector3> Normals = new(cornerCapacity);
        public PooledList<Vector2> UVs = new(cornerCapacity);
        public PooledList<int> Indices = new(indexCapacity);
        public PooledList<ulong> TriangleFaceIds = new(indexCapacity / 3);
        public PooledList<Corner> Corners = new();
        public PooledList<int> Polygon = new();
        public PooledList<int> Triangles = new();
    }
}
