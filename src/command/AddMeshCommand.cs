using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;

internal sealed class AddMeshCommand : Command
{
    private readonly HalfEdgeMesh _mesh;
    private readonly Transform3D _transform;

    public Guid MeshId { get; } = Guid.NewGuid();

    public override string Name => "Add Mesh";

    public AddMeshCommand(HalfEdgeMesh mesh, Transform3D transform)
    {
        _mesh = mesh;
        _transform = transform;
    }

    public override void Execute(Document document)
    {
        document.AddMesh(MeshId, _mesh, _transform);
    }

    public override void Undo(Document document)
    {
        bool removed = document.RemoveMesh(MeshId);
        Debug.Assert(removed);
    }
}
