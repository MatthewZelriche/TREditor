using System;

// Holds the document and transient editor state for one editing session.
public sealed class Session
{
    public Document Document { get; }

    public SelectionState Selection { get; } = new();

    public CommandStack Commands { get; }

    public Session(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        Commands = new CommandStack(this);
    }
}
