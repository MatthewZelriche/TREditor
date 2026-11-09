using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;

internal sealed class AddMeshCommand : Command
{
    private readonly Document _document;
    private readonly HalfEdgeMesh _mesh;
    private readonly Transform3D _transform;

    public Guid MeshId { get; } = Guid.NewGuid();

    public override string Name => "Add Mesh";

    public AddMeshCommand(Document document, HalfEdgeMesh mesh, Transform3D transform)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _mesh = mesh;
        _transform = transform;
    }

    public override void Execute()
    {
        _document.AddMesh(MeshId, _mesh, _transform);
    }

    public override void Undo()
    {
        bool removed = _document.RemoveMesh(MeshId);
        Debug.Assert(removed);
    }
}
