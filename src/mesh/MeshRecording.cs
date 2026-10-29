using System;
using TREditor.Mesh.Storage;

namespace TREditor.Mesh;

internal sealed class MeshPatch
{
    internal MeshPatch(
        SlotMap<VertexMapTag, Vertex>.Patch vertices,
        SlotMap<HalfEdgeMapTag, HalfEdge>.Patch halfEdges,
        SlotMap<FaceMapTag, Face>.Patch faces,
        ulong revisionBefore,
        ulong revisionAfter
    )
    {
        Vertices = vertices;
        HalfEdges = halfEdges;
        Faces = faces;
        RevisionBefore = revisionBefore;
        RevisionAfter = revisionAfter;
    }

    public int ByteSize => checked(Vertices.ByteSize + HalfEdges.ByteSize + Faces.ByteSize);

    internal SlotMap<VertexMapTag, Vertex>.Patch Vertices { get; }
    internal SlotMap<HalfEdgeMapTag, HalfEdge>.Patch HalfEdges { get; }
    internal SlotMap<FaceMapTag, Face>.Patch Faces { get; }
    internal ulong RevisionBefore { get; }
    internal ulong RevisionAfter { get; }
}

// An active mesh transaction. Dispose rolls it back unless Commit was called.
internal sealed class MeshRecording : IDisposable
{
    private HalfEdgeMesh? _mesh;
    private readonly ulong _revisionBefore;

    internal MeshRecording(HalfEdgeMesh mesh, ulong revisionBefore)
    {
        _mesh = mesh;
        _revisionBefore = revisionBefore;
    }

    public bool IsActive => _mesh is not null;

    public MeshPatch Commit()
    {
        HalfEdgeMesh mesh =
            _mesh ?? throw new InvalidOperationException("The mesh recording is no longer active.");
        MeshPatch patch = mesh.CommitRecording(_revisionBefore);
        _mesh = null;
        return patch;
    }

    public void Rollback()
    {
        HalfEdgeMesh? mesh = _mesh;
        if (mesh is null)
        {
            return;
        }

        mesh.RollbackRecording(_revisionBefore);
        _mesh = null;
    }

    public void Dispose()
    {
        Rollback();
    }
}
