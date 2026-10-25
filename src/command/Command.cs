// A reversible operation managed by a CommandStack.
public abstract class Command
{
    public abstract void Execute();

    public abstract void Undo();
}
