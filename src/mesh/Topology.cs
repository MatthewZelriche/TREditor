global using FaceID = TREditor.Mesh.Storage.SlotHandle<TREditor.Mesh.FaceMapTag>;
global using HalfEdgeID = TREditor.Mesh.Storage.SlotHandle<TREditor.Mesh.HalfEdgeMapTag>;
global using VertexID = TREditor.Mesh.Storage.SlotHandle<TREditor.Mesh.VertexMapTag>;
using Godot;

namespace TREditor.Mesh;

internal readonly struct VertexMapTag;

internal readonly struct HalfEdgeMapTag;

internal readonly struct FaceMapTag;

internal readonly record struct MeshEdge
{
    private readonly HalfEdgeMesh? _mesh;

    public HalfEdgeID First { get; }
    public HalfEdgeID Second { get; }
    public ulong Id => First.Value;

    internal MeshEdge(HalfEdgeMesh mesh, HalfEdgeID first, HalfEdgeID second)
    {
        _mesh = mesh;
        First = first;
        Second = second;
    }

    internal bool BelongsTo(HalfEdgeMesh mesh)
    {
        return ReferenceEquals(_mesh, mesh);
    }
}

internal struct Vertex
{
    public HalfEdgeID Outgoing;
    public Vector3 Position;
}

internal struct HalfEdge
{
    public VertexID Origin;
    public HalfEdgeID Twin;
    public HalfEdgeID Previous;
    public HalfEdgeID Next;
    public FaceID Face;
    public Vector2 UV;
}

internal struct Face
{
    public HalfEdgeID Boundary;
    public uint MaterialId;
}
