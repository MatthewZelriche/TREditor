using System.Collections.Generic;
using TREditor.Mesh;

internal sealed class FillFaceTool(Session session) : OneShotTool(AppActions.FillFace)
{
    internal override string RunHint => "Fill the boundary loops touched by the selected edges.";

    internal override string? Execute()
    {
        List<BoundaryFillTarget> targets = [];
        foreach (MeshSelectionGroup group in session.Selection.MeshSelections)
        {
            if (session.Document.FindMesh(group.MeshId) is { } mesh)
            {
                List<BoundaryFill> fills = mesh.FindBoundaryFills(group.ComponentIds.AsSpan());
                if (fills.Count > 0)
                {
                    targets.Add(new BoundaryFillTarget(group.MeshId, fills));
                }
            }
        }
        if (targets.Count == 0)
        {
            return "Select edges on a boundary that can be filled.";
        }

        session.Commands.Execute(new FillFaceCommand(session.Document, [.. targets]));
        return null;
    }
}
