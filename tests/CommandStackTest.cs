using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class CommandStackTest
{
    [TestCase]
    public void ExecutesUndoesAndRedoesCommands()
    {
        Session session = new(new Document());
        CommandStack stack = session.Commands;
        TestCommand command = new();

        stack.Execute(command);
        AssertThat(command.Value).IsEqual(1);
        AssertThat(stack.CanUndo).IsTrue();
        AssertThat(stack.CanRedo).IsFalse();

        AssertThat(stack.Undo()).IsTrue();
        AssertThat(command.Value).IsEqual(0);
        AssertThat(stack.CanUndo).IsFalse();
        AssertThat(stack.CanRedo).IsTrue();

        AssertThat(stack.Redo()).IsTrue();
        AssertThat(command.Value).IsEqual(1);
        AssertThat(stack.CanUndo).IsTrue();
        AssertThat(stack.CanRedo).IsFalse();
    }

    [TestCase]
    public void ExecutesCommandsInStackOrder()
    {
        CommandStack stack = new Session(new Document()).Commands;
        TestCommand first = new();
        TestCommand second = new();

        stack.Execute(first);
        stack.Execute(second);
        stack.Undo();

        AssertThat(first.Value).IsEqual(1);
        AssertThat(second.Value).IsEqual(0);
    }

    [TestCase]
    public void NewCommandClearsRedoHistory()
    {
        CommandStack stack = new Session(new Document()).Commands;

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Execute(new TestCommand());

        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void EmptyOperationsDoNothing()
    {
        CommandStack stack = new Session(new Document()).Commands;

        AssertThat(stack.Undo()).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void ClearDropsAllHistory()
    {
        CommandStack stack = new Session(new Document()).Commands;

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Clear();

        AssertThat(stack.CanUndo).IsFalse();
        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.UndoCount).IsEqual(0);
        AssertThat(stack.RedoCount).IsEqual(0);
    }

    [TestCase]
    public void HistoryLimitKeepsTheNewestCommandsAcrossBothStacks()
    {
        CommandStack stack = new Session(new Document()).Commands;
        TestCommand oldest = new();
        stack.Execute(oldest);
        for (int index = 0; index < CommandStack.HistoryLimit; index++)
        {
            stack.Execute(new TestCommand());
        }
        AssertThat(stack.RetainedCount).IsEqual(CommandStack.HistoryLimit);
        for (int index = 0; index < CommandStack.HistoryLimit; index++)
        {
            AssertThat(stack.Undo()).IsTrue();
            AssertThat(stack.RetainedCount).IsEqual(CommandStack.HistoryLimit);
        }
        AssertThat(stack.Undo()).IsFalse();
        AssertThat(stack.RedoCount).IsEqual(CommandStack.HistoryLimit);
        AssertThat(oldest.Value).IsEqual(1);
    }

    [TestCase]
    public void SessionsOwnIndependentCommandHistory()
    {
        Session firstSession = new(new Document());
        Session secondSession = new(new Document());
        TestCommand firstCommand = new();
        firstSession.Commands.Execute(firstCommand);

        AssertThat(firstSession.Commands.CanUndo).IsTrue();
        AssertThat(secondSession.Commands.CanUndo).IsFalse();

        TestCommand secondCommand = new();
        secondSession.Commands.Execute(secondCommand);

        AssertThat(firstCommand.Value).IsEqual(1);
        AssertThat(secondCommand.Value).IsEqual(1);
        AssertThat(firstSession.Commands.UndoCount).IsEqual(1);
        AssertThat(secondSession.Commands.UndoCount).IsEqual(1);
    }

    private sealed class TestCommand : Command
    {
        public int Value { get; private set; }

        public override string Name => "Test";

        public override void Execute()
        {
            Value++;
        }

        public override void Undo()
        {
            Value--;
        }
    }
}
