using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public int VertexCount => _vertices.Count;
    public int EdgeCount => _halfEdges.Count / 2;
    public int FaceCount => _faces.Count;

    public VertexID GetVertexAt(int index) => _vertices.HandleAt(index);

    public bool IsVertexIsolated(VertexID vertex) => !_vertices.Get(vertex)->Outgoing.IsValid;

    public Vector3 GetVertexCentroid()
    {
        if (_vertices.IsEmpty)
        {
            return Vector3.Zero;
        }

        Vector3 sum = Vector3.Zero;
        foreach (Vertex vertex in _vertices.AsReadOnlySpan())
        {
            sum += vertex.Position;
        }

        return sum / _vertices.Count;
    }

    public Vector3 GetFaceAreaNormal(FaceID face)
    {
        var edges = HalfEdges(face).GetEnumerator();
        if (!edges.MoveNext())
        {
            return Vector3.Zero;
        }

        // Measure from the first corner so the area calculation stays near the origin.
        Vector3 first = GetVertexPosition(GetOrigin(edges.Current));
        Vector3 normal = Vector3.Zero;
        Vector3 previous = Vector3.Zero;
        while (edges.MoveNext())
        {
            Vector3 current = GetVertexPosition(GetOrigin(edges.Current)) - first;
            GeometryMath.AccumulateNewellNormal(ref normal, previous, current);
            previous = current;
        }

        GeometryMath.AccumulateNewellNormal(ref normal, previous, Vector3.Zero);
        return normal * 0.5f;
    }
}
