using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;

internal enum VertexMergePosition
{
    First,
    Last,
    Centroid,
}

internal sealed class MergeVerticesCommand : Command
{
    private readonly Document _document;
    private readonly SelectionState _selection;
    private readonly SelectionState.Snapshot _before;
    private readonly SelectionState.Snapshot _after;
    private readonly Guid _meshId;
    private readonly HalfEdgeMesh _mesh;
    private readonly VertexID[] _vertices;
    private readonly VertexID _target;
    private readonly Vector3 _position;
    private MeshPatch? _patch;

    public override string Name => "Merge Vertices";

    public MergeVerticesCommand(
        Document document,
        SelectionState selection,
        HalfEdgeMesh mesh,
        MeshSelectionGroup group,
        VertexMergePosition position
    )
    {
        _document = document;
        _selection = selection;
        _before = selection.Capture();
        _meshId = group.MeshId;
        _mesh = mesh;
        _vertices = new VertexID[group.Count];
        for (int index = 0; index < _vertices.Length; index++)
        {
            _vertices[index] = new VertexID(group.ComponentIds[index]);
        }
        _target = position == VertexMergePosition.First ? _vertices[0] : _vertices[^1];
        if (position == VertexMergePosition.Centroid)
        {
            Vector3 sum = Vector3.Zero;
            foreach (VertexID vertex in _vertices)
            {
                sum += mesh.GetVertexPosition(vertex);
            }
            _position = sum / _vertices.Length;
        }
        else
        {
            _position = mesh.GetVertexPosition(_target);
        }
        _after = new SelectionState.Snapshot(
            SelectionMode.Vertex,
            [new MeshSelectionGroup(_meshId, [_target.Value])]
        );
    }

    public override void Execute()
    {
        _patch = _mesh.MergeVertices(_vertices, _target, _position);
        _selection.Apply(_after);
        _document.MarkMeshGeometryDirty(_meshId);
    }

    public override void Undo()
    {
        Debug.Assert(_patch is not null);
        _mesh.Revert(_patch);
        _patch = null;
        _selection.Apply(_before);
        _document.MarkMeshGeometryDirty(_meshId);
    }
}
