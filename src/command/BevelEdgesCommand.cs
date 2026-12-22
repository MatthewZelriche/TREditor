using System;
using System.Collections.Generic;
using TREditor.Mesh;

internal readonly record struct BevelTarget(MeshSelectionGroup Selection, DocumentMesh Original);

internal sealed class BevelEdgesCommand(
    Document document,
    BevelTarget[] targets,
    BevelOptions options,
    IReadOnlyDictionary<Guid, HalfEdgeMesh> before,
    IReadOnlyDictionary<Guid, HalfEdgeMesh> after
) : Command
{
    public override string Name => "Bevel Edges";
    internal BevelTarget[] Targets { get; } = targets;
    internal BevelOptions Options { get; } = options;

    public override void Execute() => document.ReplaceMeshGeometry(after);

    public override void Undo() => document.ReplaceMeshGeometry(before);
}
