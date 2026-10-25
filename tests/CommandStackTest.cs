using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class CommandStackTest
{
    [TestCase]
    public void ExecutesUndoesAndRedoesCommands()
    {
        CommandStack stack = new();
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
        CommandStack stack = new();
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
        CommandStack stack = new();

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Execute(new TestCommand());

        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void EmptyOperationsDoNothing()
    {
        CommandStack stack = new();

        AssertThat(stack.Undo()).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void ClearDropsAllHistory()
    {
        CommandStack stack = new();

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Clear();

        AssertThat(stack.CanUndo).IsFalse();
        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.UndoCount).IsEqual(0);
        AssertThat(stack.RedoCount).IsEqual(0);
    }

    private sealed class TestCommand : Command
    {
        public int Value { get; private set; }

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
