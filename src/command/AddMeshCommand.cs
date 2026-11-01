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

    public override void Execute(Session session)
    {
        session.Document.AddMesh(MeshId, _mesh, _transform);
    }

    public override void Undo(Session session)
    {
        bool removed = session.Document.RemoveMesh(MeshId);
        Debug.Assert(removed);
    }
}
