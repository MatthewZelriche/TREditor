using TREditor.Mesh;

internal sealed class BridgeEdgesTool(Session session) : OneShotTool(AppActions.BridgeEdges)
{
    internal override string RunHint => "Bridge selected boundary edges on one mesh.";

    internal override string? Execute()
    {
        var selections = session.Selection.MeshSelections;
        if (
            selections.Length != 1
            || session.Document.FindMesh(selections[0].MeshId) is not { } mesh
        )
        {
            return "Select boundary edges on one mesh.";
        }

        MeshSelectionGroup selection = selections[0];
        string? error = mesh.FindBridge(selection.ComponentIds.AsSpan(), out VertexID[][]? bridge);
        if (error is null)
        {
            session.Commands.Execute(
                new BridgeEdgesCommand(session.Document, selection.MeshId, bridge!)
            );
        }
        return error;
    }
}
