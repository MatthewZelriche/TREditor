using System;
using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class SelectionStateTest
{
    [TestCase]
    public void SelectsMultipleObjects()
    {
        Session session = new(new Document());
        CommandStack commands = session.Commands;
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();

        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[]
                {
                    new MeshSelectionGroup(first),
                    new MeshSelectionGroup(second),
                }
            )
        );

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(session.Selection.Count).IsEqual(2);
        AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(first);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(0);
        AssertThat(session.Selection.MeshSelections[1].MeshId).IsEqual(second);
        AssertThat(session.Selection.MeshSelections[1].ComponentIds.Length).IsEqual(0);
    }

    [TestCase]
    public void ComponentSelectionReplacesObjectSelectionAndUndoRestoresIt()
    {
        Session session = new(new Document());
        CommandStack commands = session.Commands;
        Guid selectedObject = Guid.NewGuid();
        Guid firstMesh = Guid.NewGuid();
        Guid secondMesh = Guid.NewGuid();
        MeshSelectionGroup first = new(firstMesh, new ulong[] { 4, 6, 8 });
        MeshSelectionGroup second = new(secondMesh, new ulong[] { 7 });
        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(selectedObject) }
            )
        );

        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Vertex,
                new[] { first, second }
            )
        );

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Vertex);
        AssertThat(session.Selection.Count).IsEqual(4);
        AssertThat(session.Selection.MeshSelections.Length).IsEqual(2);
        AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(firstMesh);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(3);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds[0]).IsEqual(4);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds[1]).IsEqual(6);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds[2]).IsEqual(8);
        AssertThat(session.Selection.MeshSelections[1].MeshId).IsEqual(secondMesh);
        AssertThat(session.Selection.MeshSelections[1].ComponentIds[0]).IsEqual(7);

        commands.Undo();

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(session.Selection.Count).IsEqual(1);
        AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(selectedObject);
        AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(0);

        commands.Redo();

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Vertex);
        AssertThat(session.Selection.Count).IsEqual(4);
        AssertThat(session.Selection.MeshSelections.Length).IsEqual(2);
    }

    [TestCase]
    public void RedoRestoresExactSelectionAndRaisesChanged()
    {
        Session session = new(new Document());
        CommandStack commands = session.Commands;
        Guid selectedObject = Guid.NewGuid();
        int changeCount = 0;
        session.Selection.Changed += () => changeCount++;
        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(selectedObject) }
            )
        );

        commands.Undo();
        commands.Redo();

        AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
        AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(selectedObject);
        AssertThat(changeCount).IsEqual(3);
    }

    [TestCase]
    public void ChangingModeClearsSelectionAndIsUndoable()
    {
        Session session = new(new Document());
        CommandStack commands = session.Commands;
        Guid selectedObject = Guid.NewGuid();
        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(selectedObject) }
            )
        );

        commands.Execute(new SelectionChangedCommand(session.Selection, SelectionMode.Face));

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Face);
        AssertThat(session.Selection.IsEmpty).IsTrue();

        commands.Undo();

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(selectedObject);
    }

    [TestCase]
    public void RejectsGroupsThatDoNotMatchTheMode()
    {
        Guid meshId = Guid.NewGuid();
        bool rejectedObjectComponents = false;
        bool rejectedEmptyComponentGroup = false;

        try
        {
            _ = new SelectionChangedCommand(
                new SelectionState(),
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(meshId, new ulong[] { 1 }) }
            );
        }
        catch (ArgumentException)
        {
            rejectedObjectComponents = true;
        }

        try
        {
            _ = new SelectionChangedCommand(
                new SelectionState(),
                SelectionMode.Vertex,
                new[] { new MeshSelectionGroup(meshId) }
            );
        }
        catch (ArgumentException)
        {
            rejectedEmptyComponentGroup = true;
        }

        AssertThat(rejectedObjectComponents).IsTrue();
        AssertThat(rejectedEmptyComponentGroup).IsTrue();
    }
}
