using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class CommandStackTest
{
    [TestCase]
    public void ExecutesUndoesAndRedoesCommands()
    {
        Document document = new();
        CommandStack stack = new(document);
        TestCommand command = new();

        stack.Execute(command);
        AssertThat(command.Value).IsEqual(1);
        AssertThat(ReferenceEquals(command.LastDocument, document)).IsTrue();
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
        CommandStack stack = new(new Document());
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
        CommandStack stack = new(new Document());

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Execute(new TestCommand());

        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void EmptyOperationsDoNothing()
    {
        CommandStack stack = new(new Document());

        AssertThat(stack.Undo()).IsFalse();
        AssertThat(stack.Redo()).IsFalse();
    }

    [TestCase]
    public void ClearDropsAllHistory()
    {
        CommandStack stack = new(new Document());

        stack.Execute(new TestCommand());
        stack.Undo();
        stack.Clear();

        AssertThat(stack.CanUndo).IsFalse();
        AssertThat(stack.CanRedo).IsFalse();
        AssertThat(stack.UndoCount).IsEqual(0);
        AssertThat(stack.RedoCount).IsEqual(0);
    }

    [TestCase]
    public void ChangingDocumentClearsHistoryAndTargetsNewDocument()
    {
        Document firstDocument = new();
        Document secondDocument = new();
        CommandStack stack = new(firstDocument);
        stack.Execute(new TestCommand());

        stack.SetDocument(secondDocument);

        AssertThat(stack.CanUndo).IsFalse();
        AssertThat(stack.CanRedo).IsFalse();

        TestCommand command = new();
        stack.Execute(command);
        AssertThat(ReferenceEquals(command.LastDocument, secondDocument)).IsTrue();
    }

    private sealed class TestCommand : Command
    {
        public int Value { get; private set; }
        public Document? LastDocument { get; private set; }

        public override string Name => "Test";

        public override void Execute(Document document)
        {
            LastDocument = document;
            Value++;
        }

        public override void Undo(Document document)
        {
            LastDocument = document;
            Value--;
        }
    }
}
