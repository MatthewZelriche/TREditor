// A reversible operation managed by a CommandStack.
public abstract class Command
{
    // User-facing name shown in the Edit menu, e.g. "Undo Add Mesh".
    public abstract string Name { get; }

    public abstract void Execute(Document document);

    public abstract void Undo(Document document);
}
