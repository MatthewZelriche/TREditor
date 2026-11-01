// A reversible session operation managed by a CommandStack.
public abstract class Command
{
    // User-facing name shown in the Edit menu, e.g. "Undo Add Mesh".
    public abstract string Name { get; }

    public abstract void Execute(Session session);

    public abstract void Undo(Session session);
}
