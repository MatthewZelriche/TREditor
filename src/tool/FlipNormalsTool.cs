using System;
using System.Linq;

internal sealed class FlipNormalsTool(Session session) : OneShotTool(AppActions.FlipNormals)
{
    internal override string? Execute()
    {
        Guid[] meshIds = session
            .Selection.MeshSelections.Where(group =>
                session.Document.FindMesh(group.MeshId) is { FaceCount: > 0 }
            )
            .Select(group => group.MeshId)
            .ToArray();
        if (meshIds.Length == 0)
        {
            return "Select at least one mesh with faces.";
        }

        session.Commands.Execute(new FlipNormalsCommand(session.Document, meshIds));
        return null;
    }
}
