using Godot;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public int VertexCount => _vertices.Count;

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
}
