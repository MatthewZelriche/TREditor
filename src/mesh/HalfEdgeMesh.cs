using System;
using System.Diagnostics;
using System.Threading;
using Godot;
using TREditor.Mesh.Storage;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh : IDisposable
{
    private static ulong _lastRevision;
    private ulong _revision;
    private bool _isRecording;

    private readonly SlotMap<VertexMapTag, Vertex> _vertices = new();
    private readonly SlotMap<HalfEdgeMapTag, HalfEdge> _halfEdges = new();
    private readonly SlotMap<FaceMapTag, Face> _faces = new();

    public HalfEdgeMesh()
        : this(NextRevision()) { }

    private HalfEdgeMesh(ulong revision) => _revision = revision;

    // A copy keeps sparse handles so the same selection works across geometry revisions.
    internal HalfEdgeMesh Copy()
    {
        HalfEdgeMesh copy = new(_revision);
        _vertices.CopyTo(copy._vertices);
        _halfEdges.CopyTo(copy._halfEdges);
        _faces.CopyTo(copy._faces);
        return copy;
    }

    public VertexID AddVertex(Vector3 position)
    {
        VertexID vertex = _vertices.Add(new Vertex { Position = position });
        MarkMutated();
        return vertex;
    }

    public HalfEdgesAroundVertexView HalfEdges(VertexID vertex)
    {
        return new HalfEdgesAroundVertexView(this, vertex);
    }

    public HalfEdgesAroundFaceView HalfEdges(FaceID face)
    {
        return new HalfEdgesAroundFaceView(this, face);
    }

    public EdgesView Edges()
    {
        return new EdgesView(this);
    }

    public FacesView Faces()
    {
        return new FacesView(this);
    }

    public Vector3 GetVertexPosition(VertexID vertex)
    {
        Vector3* position = GetPosition(vertex);
        Debug.Assert(position is not null, "Vertex handle is invalid.");
        return *position;
    }

    public void SetVertexPosition(VertexID vertex, Vector3 position)
    {
        Vector3* current = GetPositionMutable(vertex);
        Debug.Assert(current is not null, "Vertex handle is invalid.");
        *current = position;
    }

    // For temporary vertex changes that have not necessarily been committed yet
    internal void SetVertexPositionPreview(VertexID vertex, Vector3 position)
    {
        Vector3* current = GetPosition(vertex);
        Debug.Assert(current is not null && !_isRecording);
        *current = position;
    }

    public (VertexID First, VertexID Second) GetVertices(MeshEdge edge)
    {
        if (!edge.BelongsTo(this))
        {
            throw new ArgumentException("The edge does not belong to this mesh.", nameof(edge));
        }

        HalfEdge* first = _halfEdges.Get(edge.First);
        HalfEdge* second = _halfEdges.Get(edge.Second);
        if (first is null || second is null)
        {
            throw new ArgumentException("The edge contains an invalid half-edge.", nameof(edge));
        }
        Debug.Assert(first->Twin == edge.Second && second->Twin == edge.First);

        return (first->Origin, second->Origin);
    }

    public VertexID GetOrigin(HalfEdgeID halfEdge)
    {
        HalfEdge* data = _halfEdges.Get(halfEdge);
        if (data is null)
        {
            throw new ArgumentException("The half-edge is invalid.", nameof(halfEdge));
        }

        return data->Origin;
    }

    public VertexID GetDestination(HalfEdgeID halfEdge)
    {
        HalfEdge* data = _halfEdges.Get(halfEdge);
        Debug.Assert(data is not null);
        return GetOrigin(data->Twin);
    }

    public FaceID GetFace(HalfEdgeID halfEdge)
    {
        HalfEdge* data = _halfEdges.Get(halfEdge);
        Debug.Assert(data is not null);
        return data->Face;
    }

    public uint GetFaceMaterialId(FaceID face)
    {
        Face* data = _faces.Get(face);
        Debug.Assert(data is not null, "Face handle is invalid.");
        return data->MaterialId;
    }

    public void SetFaceMaterialId(FaceID face, uint materialId)
    {
        if (GetFaceMaterialId(face) == materialId)
        {
            return;
        }

        _faces.GetMutable(face)->MaterialId = materialId;
        MarkMutated();
    }

    public MeshEdge GetEdge(HalfEdgeID halfEdge)
    {
        HalfEdge* data = _halfEdges.Get(halfEdge);
        if (data is null || !data->Twin.IsValid || _halfEdges.Get(data->Twin) is null)
        {
            throw new ArgumentException("The half-edge is invalid.", nameof(halfEdge));
        }

        return halfEdge.CompareTo(data->Twin) <= 0
            ? new MeshEdge(this, halfEdge, data->Twin)
            : new MeshEdge(this, data->Twin, halfEdge);
    }

    public MeshRecording BeginRecording()
    {
        if (_isRecording)
        {
            throw new InvalidOperationException("The mesh is already recording.");
        }

        _vertices.BeginRecording();
        try
        {
            _halfEdges.BeginRecording();
            _faces.BeginRecording();
        }
        catch
        {
            if (_faces.IsRecording)
            {
                _faces.CancelRecording();
            }
            if (_halfEdges.IsRecording)
            {
                _halfEdges.CancelRecording();
            }
            _vertices.CancelRecording();
            throw;
        }

        _isRecording = true;
        return new MeshRecording(this, _revision);
    }

    public void Revert(MeshPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (_isRecording || _revision != patch.RevisionAfter)
        {
            throw new InvalidOperationException("The patch does not match the current mesh state.");
        }

        _vertices.Revert(patch.Vertices);
        _halfEdges.Revert(patch.HalfEdges);
        _faces.Revert(patch.Faces);
        _revision = patch.RevisionBefore;
    }

    internal MeshPatch CommitRecording(ulong revisionBefore)
    {
        if (!_isRecording)
        {
            throw new InvalidOperationException("The mesh is not recording.");
        }

        // A recording is one externally visible state transition regardless of
        // how many mutations it contains. Empty commits also receive a revision.
        ulong revisionAfter = NextRevision();

        MeshPatch patch = new(
            _vertices.CommitRecording(),
            _halfEdges.CommitRecording(),
            _faces.CommitRecording(),
            revisionBefore,
            revisionAfter
        );
        _revision = revisionAfter;
        _isRecording = false;
        return patch;
    }

    internal void RollbackRecording(ulong revisionBefore)
    {
        Debug.Assert(_isRecording);
        _vertices.RollbackRecording();
        _halfEdges.RollbackRecording();
        _faces.RollbackRecording();
        _revision = revisionBefore;
        _isRecording = false;
    }

    // A pointer returned by any accessor is invalidated by structural changes
    // to its backing slot map or by disposing this mesh.
    private Vector3* GetPosition(VertexID vertex)
    {
        Vertex* row = _vertices.Get(vertex);
        return row is null ? null : &row->Position;
    }

    private Vector3* GetPositionMutable(VertexID vertex)
    {
        Vertex* row = _vertices.GetMutable(vertex);
        if (row is not null)
        {
            MarkMutated();
        }
        return row is null ? null : &row->Position;
    }

    private Vector2* GetUV(HalfEdgeID halfEdge)
    {
        HalfEdge* row = _halfEdges.Get(halfEdge);
        return row is null ? null : &row->UV;
    }

    private Vector2* GetUVMutable(HalfEdgeID halfEdge)
    {
        HalfEdge* row = _halfEdges.GetMutable(halfEdge);
        if (row is not null)
        {
            MarkMutated();
        }
        return row is null ? null : &row->UV;
    }

    private void MarkMutated()
    {
        if (!_isRecording)
        {
            _revision = NextRevision();
        }
    }

    private static ulong NextRevision()
    {
        return Interlocked.Increment(ref _lastRevision);
    }

    public void Dispose()
    {
        if (_isRecording)
        {
            throw new InvalidOperationException("A mesh cannot be disposed while recording.");
        }

        _vertices.Dispose();
        _halfEdges.Dispose();
        _faces.Dispose();
    }
}
