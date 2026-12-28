using System;

internal sealed class DissolveVerticesTool(Session session)
    : OneShotTool(AppActions.DissolveVertices)
{
    internal override string RunHint =>
        "Remove selected vertices from flat surfaces or straight borders.";

    internal override string? Execute()
    {
        if (session.Selection.IsEmpty)
        {
            return "Select at least one vertex to dissolve.";
        }

        try
        {
            session.Commands.Execute(
                new DissolveVerticesCommand(session.Document, session.Selection)
            );
            return null;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }
}
