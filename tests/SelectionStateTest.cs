using System;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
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
    public void ComponentSelectionReplacesPreviousComponentsAndUndoRestoresThem()
    {
        Session session = new(new Document());
        CommandStack commands = session.Commands;
        Guid previousMesh = Guid.NewGuid();
        MeshSelectionGroup previous = new(previousMesh, [1]);
        Guid firstMesh = Guid.NewGuid();
        Guid secondMesh = Guid.NewGuid();
        MeshSelectionGroup first = new(firstMesh, new ulong[] { 4, 6, 8 });
        MeshSelectionGroup second = new(secondMesh, new ulong[] { 7 });
        session.Selection.Apply(new SelectionState.Snapshot(SelectionMode.Vertex, [previous]));

        commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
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

        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Vertex);
        AssertThat(session.Selection.Count).IsEqual(1);
        AssertThat(session.Selection.MeshSelections[0]).IsEqual(previous);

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
    [RequireGodotRuntime]
    public async Task ChangingModeClearsSelectionAndIsUndoable()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new(Vector3.One));
        try
        {
            Session session = app.CurrentSession;
            Guid selectedObject = session.Document.AddMesh(mesh, Transform3D.Identity);
            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, [new MeshSelectionGroup(selectedObject)])
            );

            app.SetSelectionMode(SelectionMode.Face);
            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Face);
            AssertThat(session.Selection.IsEmpty).IsTrue();

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(selectedObject);

            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Face);
            AssertThat(session.Selection.IsEmpty).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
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
                new[] { new MeshSelectionGroup(meshId, new ulong[] { 1 }) }
            );
        }
        catch (ArgumentException)
        {
            rejectedObjectComponents = true;
        }

        SelectionState vertexSelection = new();
        vertexSelection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Vertex));
        try
        {
            _ = new SelectionChangedCommand(
                vertexSelection,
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
