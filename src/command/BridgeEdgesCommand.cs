using System;
using System.Diagnostics;
using TREditor.Mesh;

internal sealed class BridgeEdgesCommand(Document document, Guid meshId, VertexID[][] bridge)
    : Command
{
    private MeshPatch? _patch;

    public override string Name => "Bridge Edges";

    public override void Execute()
    {
        using MeshRecording recording = document.GetMesh(meshId).BeginBridge(bridge);
        _patch = recording.Commit();
        document.MarkMeshGeometryDirty(meshId);
    }

    public override void Undo()
    {
        Debug.Assert(_patch is not null);
        document.GetMesh(meshId).Revert(_patch);
        _patch = null;
        document.MarkMeshGeometryDirty(meshId);
    }
}
