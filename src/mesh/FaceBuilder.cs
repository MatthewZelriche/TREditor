using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public FaceID AddFace(ReadOnlySpan<VertexID> vertices, ReadOnlySpan<Vector2> cornerUVs)
    {
        if (vertices.Length < 3 || cornerUVs.Length != vertices.Length)
        {
            return default;
        }

        return FinishAddFace(BuildFace(vertices, cornerUVs));
    }

    public FaceID AddFace(ReadOnlySpan<VertexID> vertices)
    {
        if (vertices.Length < 3)
        {
            return default;
        }

        using PooledBuffer<Vector2> cornerUVs = new(vertices.Length);
        return !GeneratePlanarUVs(vertices, cornerUVs.Span)
            ? default
            : FinishAddFace(BuildFace(vertices, cornerUVs.Span));
    }

    private FaceID FinishAddFace(FaceID face)
    {
        if (face.IsValid)
        {
            MarkMutated();
        }
        return face;
    }

    private FaceID BuildFace(
        ReadOnlySpan<VertexID> vertices,
        ReadOnlySpan<Vector2> cornerUVs
    )
    {
        using PooledBuffer<VertexID> sortedVertices = new(vertices.Length);
        using PooledBuffer<HalfEdgeID> faceEdges = new(vertices.Length);
        faceEdges.Span.Clear();

        FaceBuilder builder = new(this, vertices, cornerUVs, faceEdges.Span);
        return builder.Run(sortedVertices.Span);
    }

    private bool GeneratePlanarUVs(ReadOnlySpan<VertexID> vertices, Span<Vector2> cornerUVs)
    {
        Debug.Assert(vertices.Length == cornerUVs.Length);

        Vector3* firstPosition = GetPosition(vertices[0]);
        if (firstPosition is null)
        {
            return false;
        }

        Vector3 normal = default;
        Vector3 minimum = *firstPosition;
        Vector3 maximum = *firstPosition;

        for (int index = 0; index < vertices.Length; index++)
        {
            Vector3* current = GetPosition(vertices[index]);
            Vector3* next = GetPosition(vertices[(index + 1) % vertices.Length]);
            if (current is null || next is null)
            {
                return false;
            }

            GeometryMath.AccumulateNewellNormal(ref normal, *current, *next);

            minimum.X = MathF.Min(minimum.X, current->X);
            minimum.Y = MathF.Min(minimum.Y, current->Y);
            minimum.Z = MathF.Min(minimum.Z, current->Z);
            maximum.X = MathF.Max(maximum.X, current->X);
            maximum.Y = MathF.Max(maximum.Y, current->Y);
            maximum.Z = MathF.Max(maximum.Z, current->Z);
        }

        Vector3.Axis droppedAxis =
            normal == Vector3.Zero
                ? (maximum - minimum).MinAxisIndex()
                : normal.Abs().MaxAxisIndex();

        for (int index = 0; index < vertices.Length; index++)
        {
            Vector3* position = GetPosition(vertices[index]);
            Debug.Assert(position is not null);
            cornerUVs[index] = GeometryMath.ProjectToPlane(
                *position,
                droppedAxis,
                ProjectionOrder.CoordinateAscending
            );
        }

        Vector2 uvMinimum = cornerUVs[0];
        Vector2 uvMaximum = cornerUVs[0];
        foreach (Vector2 uv in cornerUVs)
        {
            uvMinimum.X = MathF.Min(uvMinimum.X, uv.X);
            uvMinimum.Y = MathF.Min(uvMinimum.Y, uv.Y);
            uvMaximum.X = MathF.Max(uvMaximum.X, uv.X);
            uvMaximum.Y = MathF.Max(uvMaximum.Y, uv.Y);
        }

        float scale = MathF.Max(uvMaximum.X - uvMinimum.X, uvMaximum.Y - uvMinimum.Y);
        if (scale > 0f)
        {
            for (int index = 0; index < cornerUVs.Length; index++)
            {
                cornerUVs[index] = (cornerUVs[index] - uvMinimum) / scale;
            }
        }

        return true;
    }

    private ref struct FaceBuilder
    {
        private readonly HalfEdgeMesh _mesh;
        private readonly ReadOnlySpan<VertexID> _vertices;
        private readonly ReadOnlySpan<Vector2> _cornerUVs;
        private readonly Span<HalfEdgeID> _faceEdges;
        private int _newEdgeCount;

        public FaceBuilder(
            HalfEdgeMesh mesh,
            ReadOnlySpan<VertexID> vertices,
            ReadOnlySpan<Vector2> cornerUVs,
            Span<HalfEdgeID> faceEdges
        )
        {
            _mesh = mesh;
            _vertices = vertices;
            _cornerUVs = cornerUVs;
            _faceEdges = faceEdges;
            _newEdgeCount = 0;
        }

        public FaceID Run(Span<VertexID> sortedVertices)
        {
            if (!ValidateVertices(sortedVertices) || !ResolveEdges() || !ValidateVertexFans())
            {
                return default;
            }

            int requiredHalfEdgeCount = checked(
                _mesh._halfEdges.Count + checked(_newEdgeCount * 2)
            );
            _mesh._halfEdges.EnsureCapacity(requiredHalfEdgeCount);
            _mesh._faces.EnsureCapacity(checked(_mesh._faces.Count + 1));

            FaceID face = _mesh._faces.Add();
            ConstructEdges(face);
            ConnectTopology(face);

            Face* faceData = _mesh._faces.GetMutable(face);
            Debug.Assert(faceData is not null);
            faceData->Boundary = _faceEdges[0];
            return face;
        }

        private bool ValidateVertices(Span<VertexID> sortedVertices)
        {
            Debug.Assert(_vertices.Length == sortedVertices.Length);
            _vertices.CopyTo(sortedVertices);
            sortedVertices.Sort();

            for (int index = 0; index < _vertices.Length; index++)
            {
                if (!_mesh._vertices.Contains(_vertices[index]))
                {
                    return false;
                }
                if (index > 0 && sortedVertices[index] == sortedVertices[index - 1])
                {
                    return false;
                }
            }

            return true;
        }

        private bool ResolveEdges()
        {
            Debug.Assert(_vertices.Length == _faceEdges.Length);

            for (int index = 0; index < _vertices.Length; index++)
            {
                VertexID origin = _vertices[index];
                VertexID destination = _vertices[(index + 1) % _vertices.Length];
                HalfEdgeID existing = _mesh.FindHalfEdge(origin, destination);

                if (!existing.IsValid)
                {
                    _newEdgeCount++;
                    continue;
                }

                HalfEdge* halfEdge = _mesh._halfEdges.Get(existing);
                Debug.Assert(halfEdge is not null);
                if (halfEdge->Face.IsValid)
                {
                    return false;
                }

                HalfEdge* twin = _mesh._halfEdges.Get(halfEdge->Twin);
                HalfEdge* previous = _mesh._halfEdges.Get(halfEdge->Previous);
                HalfEdge* next = _mesh._halfEdges.Get(halfEdge->Next);
                Debug.Assert(
                    twin is not null && twin->Twin == existing && twin->Origin == destination
                );
                Debug.Assert(twin->Face.IsValid);
                Debug.Assert(previous is not null && !previous->Face.IsValid);
                Debug.Assert(next is not null && !next->Face.IsValid);

                _faceEdges[index] = existing;
            }

            return true;
        }

        private bool ValidateVertexFans()
        {
            Debug.Assert(_vertices.Length == _faceEdges.Length);

            for (int index = 0; index < _vertices.Length; index++)
            {
                int incomingIndex = (index + _vertices.Length - 1) % _vertices.Length;
                HalfEdgeID incoming = _faceEdges[incomingIndex];
                HalfEdgeID outgoing = _faceEdges[index];
                bool incomingReused = incoming.IsValid;
                bool outgoingReused = outgoing.IsValid;
                Vertex* vertex = _mesh._vertices.Get(_vertices[index]);
                Debug.Assert(vertex is not null);

                if (!vertex->Outgoing.IsValid)
                {
                    Debug.Assert(!incomingReused && !outgoingReused);
                    continue;
                }

                if (!incomingReused && !outgoingReused)
                {
                    return false;
                }

                if (incomingReused && outgoingReused)
                {
                    HalfEdge* incomingData = _mesh._halfEdges.Get(incoming);
                    HalfEdge* outgoingData = _mesh._halfEdges.Get(outgoing);
                    Debug.Assert(incomingData is not null && outgoingData is not null);
                    if (incomingData->Next != outgoing || outgoingData->Previous != incoming)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private void ConstructEdges(FaceID face)
        {
            Debug.Assert(
                _vertices.Length == _cornerUVs.Length && _vertices.Length == _faceEdges.Length
            );

            for (int index = 0; index < _vertices.Length; index++)
            {
                HalfEdgeID faceEdge = _faceEdges[index];
                if (faceEdge.IsValid)
                {
                    HalfEdge* halfEdge = _mesh._halfEdges.GetMutable(faceEdge);
                    Debug.Assert(halfEdge is not null);
                    halfEdge->Face = face;
                    halfEdge->UV = _cornerUVs[index];
                    continue;
                }

                int nextIndex = (index + 1) % _vertices.Length;
                faceEdge = _mesh._halfEdges.Add(
                    new HalfEdge
                    {
                        Origin = _vertices[index],
                        Face = face,
                        UV = _cornerUVs[index],
                    }
                );
                HalfEdgeID twin = _mesh._halfEdges.Add(
                    new HalfEdge { Origin = _vertices[nextIndex], Twin = faceEdge }
                );

                HalfEdge* halfEdgeData = _mesh._halfEdges.GetMutable(faceEdge);
                Debug.Assert(halfEdgeData is not null);
                halfEdgeData->Twin = twin;
                _faceEdges[index] = faceEdge;
            }
        }

        private void ConnectTopology(FaceID face)
        {
            Debug.Assert(_vertices.Length == _faceEdges.Length);

            for (int index = 0; index < _vertices.Length; index++)
            {
                int incomingIndex = (index + _vertices.Length - 1) % _vertices.Length;
                HalfEdgeID incoming = _faceEdges[incomingIndex];
                HalfEdgeID outgoing = _faceEdges[index];
                HalfEdge* incomingData = _mesh._halfEdges.GetMutable(incoming);
                HalfEdge* outgoingData = _mesh._halfEdges.GetMutable(outgoing);
                Debug.Assert(incomingData is not null && outgoingData is not null);

                HalfEdge* incomingTwin = _mesh._halfEdges.Get(incomingData->Twin);
                HalfEdge* outgoingTwin = _mesh._halfEdges.Get(outgoingData->Twin);
                Debug.Assert(incomingTwin is not null && outgoingTwin is not null);
                bool incomingReused = incomingTwin->Face.IsValid;
                bool outgoingReused = outgoingTwin->Face.IsValid;

                if (!incomingReused && !outgoingReused)
                {
                    _mesh.LinkHalfEdges(outgoingData->Twin, incomingData->Twin);
                }
                else if (incomingReused && !outgoingReused)
                {
                    _mesh.LinkHalfEdges(outgoingData->Twin, incomingData->Next);
                }
                else if (!incomingReused && outgoingReused)
                {
                    _mesh.LinkHalfEdges(outgoingData->Previous, incomingData->Twin);
                }

                Vertex* vertex = _mesh._vertices.GetMutable(_vertices[index]);
                Debug.Assert(vertex is not null);
                vertex->Outgoing = outgoing;
            }

            for (int index = 0; index < _faceEdges.Length; index++)
            {
                int previousIndex = (index + _faceEdges.Length - 1) % _faceEdges.Length;
                int nextIndex = (index + 1) % _faceEdges.Length;
                HalfEdge* halfEdge = _mesh._halfEdges.GetMutable(_faceEdges[index]);
                Debug.Assert(halfEdge is not null);
                halfEdge->Previous = _faceEdges[previousIndex];
                halfEdge->Next = _faceEdges[nextIndex];
                halfEdge->Face = face;
            }
        }
    }
}
