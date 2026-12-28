using System.Diagnostics;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    // Enumerates each undirected edge once.
    public readonly struct EdgesView
    {
        private readonly HalfEdgeMesh? _mesh;

        internal EdgesView(HalfEdgeMesh mesh)
        {
            _mesh = mesh;
        }

        public Enumerator GetEnumerator()
        {
            return _mesh is null ? default : new Enumerator(_mesh);
        }

        public struct Enumerator
        {
            private readonly HalfEdgeMesh? _mesh;
            private int _index;

            internal Enumerator(HalfEdgeMesh mesh)
            {
                _mesh = mesh;
                _index = 0;
                Current = default;
            }

            public MeshEdge Current { get; private set; }

            public bool MoveNext()
            {
                if (_mesh is null)
                {
                    return false;
                }

                while (_index < _mesh._halfEdges.Count)
                {
                    HalfEdgeID halfEdgeID = _mesh._halfEdges.HandleAt(_index++);
                    HalfEdge* halfEdge = _mesh._halfEdges.Get(halfEdgeID);
                    Debug.Assert(halfEdge is not null && halfEdge->Twin.IsValid);
                    if (halfEdgeID.CompareTo(halfEdge->Twin) > 0)
                    {
                        continue;
                    }

                    HalfEdge* twin = _mesh._halfEdges.Get(halfEdge->Twin);
                    Debug.Assert(twin is not null);
                    Current = new MeshEdge(_mesh, halfEdgeID, halfEdge->Twin);
                    return true;
                }

                Current = default;
                return false;
            }
        }
    }

    // Enumerates each live face handle in dense storage order.
    public readonly struct FacesView
    {
        private readonly HalfEdgeMesh? _mesh;

        internal FacesView(HalfEdgeMesh mesh)
        {
            _mesh = mesh;
        }

        public Enumerator GetEnumerator()
        {
            return _mesh is null ? default : new Enumerator(_mesh);
        }

        public struct Enumerator
        {
            private readonly HalfEdgeMesh? _mesh;
            private int _index;

            internal Enumerator(HalfEdgeMesh mesh)
            {
                _mesh = mesh;
                _index = 0;
                Current = default;
            }

            public FaceID Current { get; private set; }

            public bool MoveNext()
            {
                if (_mesh is null || _index >= _mesh._faces.Count)
                {
                    Current = default;
                    return false;
                }

                Current = _mesh._faces.HandleAt(_index++);
                return true;
            }
        }
    }

    // Enumerates every outgoing half-edge in a vertex's connected fan,
    // including boundary half-edges whose face is invalid.
    public readonly struct HalfEdgesAroundVertexView
    {
        private readonly HalfEdgeMesh? _mesh;
        private readonly VertexID _vertex;

        internal HalfEdgesAroundVertexView(HalfEdgeMesh mesh, VertexID vertex)
        {
            _mesh = mesh;
            _vertex = vertex;
        }

        public Enumerator GetEnumerator()
        {
            if (_mesh is null)
            {
                return default;
            }

            return new Enumerator(_mesh, First(_mesh, _vertex), _mesh._halfEdges.Count);
        }

        private static HalfEdgeID First(HalfEdgeMesh mesh, VertexID vertex)
        {
            Vertex* vertexData = mesh._vertices.Get(vertex);
            if (vertexData is null || !vertexData->Outgoing.IsValid)
            {
                return default;
            }

            HalfEdge* outgoing = mesh._halfEdges.Get(vertexData->Outgoing);
            Debug.Assert(
                outgoing is not null && outgoing->Origin == vertex,
                "Vertex has an invalid outgoing half-edge."
            );
            return vertexData->Outgoing;
        }

        private static HalfEdgeID Next(HalfEdgeMesh mesh, HalfEdgeID halfEdge, HalfEdgeID first)
        {
            HalfEdge* halfEdgeData = mesh._halfEdges.Get(halfEdge);
            Debug.Assert(
                halfEdgeData is not null,
                "Vertex circulator contains an invalid half-edge."
            );
            Debug.Assert(halfEdgeData->Twin.IsValid, "Half-edge has no twin.");

            HalfEdge* twin = mesh._halfEdges.Get(halfEdgeData->Twin);
            Debug.Assert(twin is not null, "Half-edge has an invalid twin.");

            HalfEdgeID nextHalfEdge = twin->Next;
            HalfEdge* nextData = mesh._halfEdges.Get(nextHalfEdge);
            Debug.Assert(
                nextData is not null && nextData->Origin == halfEdgeData->Origin,
                "Half-edge traversal left the vertex fan."
            );

            return nextHalfEdge == first ? default : nextHalfEdge;
        }

        public struct Enumerator
        {
            private readonly HalfEdgeMesh? _mesh;
            private readonly HalfEdgeID _first;
            private HalfEdgeID _next;
            private int _remaining;

            internal Enumerator(HalfEdgeMesh mesh, HalfEdgeID first, int halfEdgeCount)
            {
                _mesh = mesh;
                _first = first;
                _next = first;
                _remaining = halfEdgeCount;
                Current = default;
            }

            public HalfEdgeID Current { get; private set; }

            public bool MoveNext()
            {
                if (!_next.IsValid)
                {
                    Current = default;
                    return false;
                }

                Debug.Assert(_mesh is not null);
                if (_remaining == 0)
                {
                    Debug.Fail("Corrupt vertex fan does not terminate.");
                    Current = default;
                    _next = default;
                    return false;
                }

                Current = _next;
                _remaining--;
                _next = Next(_mesh!, Current, _first);
                return true;
            }
        }
    }

    // Enumerates the half-edges forming a face boundary in face order.
    public readonly struct HalfEdgesAroundFaceView
    {
        private readonly HalfEdgeMesh? _mesh;
        private readonly FaceID _face;

        internal HalfEdgesAroundFaceView(HalfEdgeMesh mesh, FaceID face)
        {
            _mesh = mesh;
            _face = face;
        }

        public Enumerator GetEnumerator()
        {
            if (_mesh is null)
            {
                return default;
            }

            return new Enumerator(_mesh, First(_mesh, _face), _mesh._halfEdges.Count);
        }

        private static HalfEdgeID First(HalfEdgeMesh mesh, FaceID face)
        {
            Face* faceData = mesh._faces.Get(face);
            if (faceData is null)
            {
                return default;
            }

            HalfEdge* boundary = mesh._halfEdges.Get(faceData->Boundary);
            Debug.Assert(
                boundary is not null && boundary->Face == face,
                "Face has an invalid boundary half-edge."
            );
            return faceData->Boundary;
        }

        private static HalfEdgeID Next(HalfEdgeMesh mesh, HalfEdgeID halfEdge, HalfEdgeID first)
        {
            HalfEdge* halfEdgeData = mesh._halfEdges.Get(halfEdge);
            Debug.Assert(
                halfEdgeData is not null,
                "Face circulator contains an invalid half-edge."
            );

            HalfEdgeID nextHalfEdge = halfEdgeData->Next;
            HalfEdge* nextData = mesh._halfEdges.Get(nextHalfEdge);
            Debug.Assert(
                nextData is not null && nextData->Face == halfEdgeData->Face,
                "Half-edge traversal left the face boundary."
            );

            return nextHalfEdge == first ? default : nextHalfEdge;
        }

        public struct Enumerator
        {
            private readonly HalfEdgeMesh? _mesh;
            private readonly HalfEdgeID _first;
            private HalfEdgeID _next;
            private int _remaining;

            internal Enumerator(HalfEdgeMesh mesh, HalfEdgeID first, int halfEdgeCount)
            {
                _mesh = mesh;
                _first = first;
                _next = first;
                _remaining = halfEdgeCount;
                Current = default;
            }

            public HalfEdgeID Current { get; private set; }

            public bool MoveNext()
            {
                if (!_next.IsValid)
                {
                    Current = default;
                    return false;
                }

                Debug.Assert(_mesh is not null);
                if (_remaining == 0)
                {
                    Debug.Fail("Corrupt face boundary does not terminate.");
                    Current = default;
                    _next = default;
                    return false;
                }

                Current = _next;
                _remaining--;
                _next = Next(_mesh!, Current, _first);
                return true;
            }
        }
    }
}
