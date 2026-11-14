using System;
using System.Threading.Tasks;
using Godot;
using GdUnit4;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class TransformToolTest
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

    [TestCase]
    [RequireGodotRuntime]
    public async Task ClickingEmptySpaceClearsSelectionAndUndoRestoresIt()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Object,
                new[] { new MeshSelectionGroup(meshId) }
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
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            Click(
                tool,
                new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward)
            );

            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(meshId);
        }
        finally
        {
            synchronizer.Dispose();
            visualRoot.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task FacePickingSupportsUndoRedoAndAdditiveVisualization()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Commands.Execute(
            new SelectionChangedCommand(session.Selection, SelectionMode.Face)
        );
        Node3D visualRoot = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        TestTransformTool tool = new(
            session.Document,
            session.Commands,
            session.Selection,
            synchronizer.Picking,
            visuals
        );
        tool.Activate(viewportArea);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray frontRay = new(new Vector3(0f, 0f, 2f), Vector3.Forward);
            Ray sideRay = new(new Vector3(2f, 0f, 0f), Vector3.Left);
            ComponentHitResult front = synchronizer
                .Picking.PickFace(frontRay)
                .GetValueOrDefault();
            ComponentHitResult side = synchronizer
                .Picking.PickFace(sideRay)
                .GetValueOrDefault();
            AssertThat(front.ComponentId != side.ComponentId).IsTrue();

            Click(tool, frontRay);

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Face);
            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(meshId);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount())
                .IsEqual(1);

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(visualRoot.HasNode("FaceHighlights")).IsFalse();

            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount())
                .IsEqual(1);

            Click(tool, sideRay, shiftPressed: true);

            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(2);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[1])
                .IsEqual(side.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount())
                .IsEqual(2);

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(1);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount())
                .IsEqual(1);

            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(2);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount())
                .IsEqual(2);
        }
        finally
        {
            tool.Deactivate(viewportArea);
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            synchronizer.Dispose();
            viewportArea.Free();
            visualRoot.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task VertexAndEdgePickingUseTheirComponentVisuals()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Commands.Execute(
            new SelectionChangedCommand(session.Selection, SelectionMode.Vertex)
        );
        Node3D visualRoot = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        TestTransformTool tool = new(
            session.Document,
            session.Commands,
            session.Selection,
            synchronizer.Picking,
            visuals
        );
        tool.Activate(viewportArea);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);

            Ray vertexRay = new(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward);
            ComponentPickQuery vertexPick = CreatePickQuery(visualRoot, vertexRay);
            Hover(tool, vertexPick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            Click(tool, vertexPick);
            Hover(
                tool,
                CreatePickQuery(
                    visualRoot,
                    new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward)
                )
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Vertex);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, SelectionMode.Edge)
            );
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsFalse();
            AssertThat(visualRoot.HasNode("EdgeHighlights")).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);

            Ray edgeRay = new(new Vector3(0f, 0.5f, 2f), Vector3.Forward);
            ComponentPickQuery edgePick = CreatePickQuery(visualRoot, edgeRay);
            Hover(tool, edgePick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            Click(tool, edgePick);
            Hover(
                tool,
                CreatePickQuery(
                    visualRoot,
                    new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward)
                )
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Edge);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);
        }
        finally
        {
            tool.Deactivate(viewportArea);
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            synchronizer.Dispose();
            viewportArea.Free();
            visualRoot.Free();
        }
    }

    private static void Click(
        TestTransformTool tool,
        Ray ray,
        bool shiftPressed = false
    )
    {
        using InputEventMouseButton click = new()
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
            ShiftPressed = shiftPressed,
        };
        tool.ReceiveInput(new ViewportInputEvent(ray, click));
    }

    private static void Hover(TestTransformTool tool, Ray ray)
    {
        using InputEventMouseMotion motion = new();
        tool.ReceiveInput(new ViewportInputEvent(ray, motion));
    }

    private static void Click(
        TestTransformTool tool,
        ComponentPickQuery query,
        bool shiftPressed = false
    )
    {
        using InputEventMouseButton click = new()
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
            ShiftPressed = shiftPressed,
        };
        tool.ReceiveInput(new ViewportInputEvent(query.Ray, click, null, query));
    }

    private static void Hover(TestTransformTool tool, ComponentPickQuery query)
    {
        using InputEventMouseMotion motion = new();
        tool.ReceiveInput(new ViewportInputEvent(query.Ray, motion, null, query));
    }

    private static ComponentPickQuery CreatePickQuery(Node3D world, Ray ray)
    {
        Camera3D? camera = world.GetNodeOrNull<Camera3D>("ComponentPickCamera");
        if (camera is null)
        {
            camera = new Camera3D { Name = "ComponentPickCamera" };
            world.AddChild(camera);
        }

        Vector3 direction = ray.Direction.Normalized();
        Vector3 up = Mathf.Abs(direction.Dot(Vector3.Up)) > 0.99f
            ? Vector3.Right
            : Vector3.Up;
        camera.GlobalPosition = ray.Origin;
        camera.LookAt(ray.Origin + direction, up);
        Vector2 screenPosition = camera.GetViewport().GetVisibleRect().Size / 2f;
        return new ComponentPickQuery(ray, camera, screenPosition);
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

        public TestTransformTool(
            Document document,
            CommandStack commands,
            SelectionState selection,
            PickingService picking,
            EditorVisualService visuals
        )
            : base(document, commands, selection, picking, visuals) { }

        public void ReceiveInput(ViewportInputEvent @event)
        {
            base.OnInputReceived(@event);
        }
    }

    private sealed partial class TestMainViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
