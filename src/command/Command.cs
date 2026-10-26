// A reversible operation managed by a CommandStack.
public abstract class Command
{
    public abstract void Execute(Document document);

    public abstract void Undo(Document document);
}
