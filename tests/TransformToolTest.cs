using System;
using System.Threading.Tasks;
using Godot;
using GdUnit4;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class TransformToolTest
{
    [TestCase]
    [RequireGodotRuntime]
    public void TransformModeKeybindingsTransitionBetweenTranslateRotateAndScale()
    {
        new Keybindings(AppActions.All);
        Node3D visualRoot = new();
        PickingService picking = new(visualRoot);
        try
        {
            Session session = new(new Document());
            TestTransformTool tool = new(
                session.Document,
                session.Commands,
                session.Selection,
                picking
            );

            AssertThat(tool.Mode).IsEqual(TransformMode.Translate);
            tool.ReceiveInput(
                new ViewportInputEvent(
                    null,
                    new InputEventKey { PhysicalKeycode = Key.R, Pressed = true }
                )
            );
            AssertThat(tool.Mode).IsEqual(TransformMode.Rotate);
            tool.ReceiveInput(
                new ViewportInputEvent(
                    null,
                    new InputEventKey { PhysicalKeycode = Key.Y, Pressed = true }
                )
            );
            AssertThat(tool.Mode).IsEqual(TransformMode.Scale);
            tool.ReceiveInput(
                new ViewportInputEvent(
                    null,
                    new InputEventKey { PhysicalKeycode = Key.T, Pressed = true }
                )
            );
            AssertThat(tool.Mode).IsEqual(TransformMode.Translate);
        }
        finally
        {
            picking.Dispose();
            visualRoot.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ClickingMeshSelectsItsDocumentObject()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        Node3D visualRoot = new();
        tree.Root.AddChild(visualRoot);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document);
        try
        {
            TestTransformTool tool = new(
                session.Document,
                session.Commands,
                session.Selection,
                synchronizer.Picking
            );
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
            };
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            tool.ReceiveInput(
                new ViewportInputEvent(
                    new Ray(new Vector3(0f, 0f, 2f), Vector3.Forward),
                    click
                )
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(meshId);
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Change Selection");
        }
        finally
        {
            synchronizer.Dispose();
            visualRoot.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ShiftClickingAddsMeshToSelection()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh firstMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        using HalfEdgeMesh secondMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid first = session.Document.AddMesh(firstMesh, Transform3D.Identity);
        Guid second = session.Document.AddMesh(
            secondMesh,
            new Transform3D(Basis.Identity, Vector3.Right * 2f)
        );
        session.Commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(first) }
            )
        );
        Node3D visualRoot = new();
        tree.Root.AddChild(visualRoot);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document);
        try
        {
            TestTransformTool tool = new(
                session.Document,
                session.Commands,
                session.Selection,
                synchronizer.Picking
            );
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                ShiftPressed = true,
            };
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            tool.ReceiveInput(
                new ViewportInputEvent(
                    new Ray(new Vector3(2f, 0f, 2f), Vector3.Forward),
                    click
                )
            );

            AssertThat(session.Selection.MeshSelections.Length).IsEqual(2);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(first);
            AssertThat(session.Selection.MeshSelections[1].MeshId).IsEqual(second);
        }
        finally
        {
            synchronizer.Dispose();
            visualRoot.Free();
        }
    }

    private sealed class TestTransformTool : TransformTool
    {
        public TestTransformTool(
            Document document,
            CommandStack commands,
            SelectionState selection,
            PickingService picking
        )
            : base(document, commands, selection, picking) { }

        public void ReceiveInput(ViewportInputEvent @event)
        {
            base.OnInputReceived(@event);
        }
    }
}
