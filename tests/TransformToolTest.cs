using System;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Gizmo3DPlugin;
using Godot;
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
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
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
                new ViewportInputEvent(new Ray(new Vector3(0f, 0f, 2f), Vector3.Forward), click)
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
            new SelectionChangedCommand(session.Selection, new[] { new MeshSelectionGroup(first) })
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
                new ViewportInputEvent(new Ray(new Vector3(2f, 0f, 2f), Vector3.Forward), click)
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
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Commands.Execute(
            new SelectionChangedCommand(session.Selection, new[] { new MeshSelectionGroup(meshId) })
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

            Click(tool, new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward));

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
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Face));
        Node3D visualRoot = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document, visuals);
        TestTransformTool tool = new(
            session.Document,
            session.Commands,
            session.Selection,
            synchronizer,
            visuals
        );
        tool.Activate(viewportArea);

        MeshInstance3D ReadOverlay() =>
            visualRoot.GetNode<MeshInstance3D>($"FaceHighlights/FaceHighlight_{meshId:N}");

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray frontRay = new(new Vector3(0f, 0f, 2f), Vector3.Forward);
            Ray sideRay = new(new Vector3(2f, 0f, 0f), Vector3.Left);
            ComponentHitResult front = synchronizer.Picking.PickFace(frontRay).GetValueOrDefault();
            ComponentHitResult side = synchronizer.Picking.PickFace(sideRay).GetValueOrDefault();
            AssertThat(front.ComponentId != side.ComponentId).IsTrue();

            Hover(tool, frontRay);
            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(visualRoot.HasNode("FaceHighlightHover")).IsTrue();
            MeshInstance3D hovered = visualRoot.GetNode<MeshInstance3D>("FaceHighlightHover");
            float hoverOpacity = ((StandardMaterial3D)hovered.MaterialOverride).AlbedoColor.A;

            Click(tool, frontRay);

            AssertThat(visualRoot.HasNode("FaceHighlightHover")).IsFalse();
            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Face);
            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(meshId);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount()).IsEqual(1);

            MeshInstance3D selected = ReadOverlay();
            float selectedOpacity = ((StandardMaterial3D)selected.MaterialOverride).AlbedoColor.A;
            AssertThat(hoverOpacity).IsGreater(0f);
            AssertThat(hoverOpacity).IsLess(selectedOpacity);

            Hover(tool, frontRay);
            AssertThat(visualRoot.HasNode("FaceHighlightHover")).IsFalse();
            Hover(tool, sideRay);
            AssertThat(visualRoot.HasNode("FaceHighlightHover")).IsTrue();
            Hover(tool, new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward));
            AssertThat(visualRoot.HasNode("FaceHighlightHover")).IsFalse();
            AssertThat(selected.IsInsideTree()).IsTrue();
            AssertThat(session.Selection.Count).IsEqual(1);

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(visualRoot.HasNode("FaceHighlights")).IsFalse();

            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount()).IsEqual(1);

            Click(tool, sideRay, shiftPressed: true);

            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(2);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0])
                .IsEqual(front.ComponentId);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[1])
                .IsEqual(side.ComponentId);
            AssertThat(visualRoot.GetNode<Node3D>("FaceHighlights").GetChildCount()).IsEqual(1);
            Vector3[] frontTriangles = mesh.Triangulate(new FaceID(front.ComponentId))
                .ToArrayMesh()!
                .GetFaces();
            Vector3[] sideTriangles = mesh.Triangulate(new FaceID(side.ComponentId))
                .ToArrayMesh()!
                .GetFaces();
            AssertThat(
                    ReadOverlay()
                        .Mesh.GetFaces()
                        .SequenceEqual(frontTriangles.Concat(sideTriangles))
                )
                .IsTrue();

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(1);
            AssertThat(ReadOverlay().Mesh.GetFaces().SequenceEqual(frontTriangles)).IsTrue();

            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(2);
            AssertThat(ReadOverlay().Mesh.GetFaces().Length).IsEqual(12);
        }
        finally
        {
            tool.Deactivate(viewportArea);
            synchronizer.Dispose();
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            viewportArea.Free();
            visualRoot.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task LocalCylinderFaceDragsSnapAlongTheNormalAndTangentPlane()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TransformSpace previousSpace = GlobalSettings.ComponentTransformSpace;
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.ComponentTransformSpace = TransformSpace.World;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateCylinder(new(1f, 2f, 8));
        try
        {
            OptionButton selector = app.GetNode<OptionButton>(
                "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer/TransformSpace"
            );
            AssertThat(selector.Disabled).IsTrue();
            AssertThat(selector.GetItemText(selector.Selected)).IsEqual("World");

            Guid meshId = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            FaceID face = new(0);
            VertexID vertex = new(0);
            Vector3 before = mesh.GetVertexPosition(vertex);
            CommandStack commands = app.CurrentSession.Commands;
            void SelectFace()
            {
                app.SetSelectionMode(SelectionMode.Face);
                commands.Execute(
                    new SelectionChangedCommand(
                        app.CurrentSession.Selection,
                        [new MeshSelectionGroup(meshId, [face.Value])]
                    )
                );
            }
            SelectFace();
            AssertThat(selector.Disabled).IsFalse();
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            Vector3 normal = new(Mathf.Cos(Mathf.Pi / 8f), 0f, Mathf.Sin(Mathf.Pi / 8f));
            AssertThat(pivot.GlobalBasis.Y.IsEqualApprox(normal)).IsTrue();

            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;
            camera.GlobalPosition = pivot.GlobalPosition + pivot.GlobalBasis * new Vector3(4, 6, 3);
            camera.LookAt(pivot.GlobalPosition);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            Vector3 origin = pivot.GlobalPosition;
            Basis localBasis = pivot.GlobalBasis;
            float gizmoScale = GetGizmoScale(gizmo, camera, origin);
            // Pick the center of the Gizmo3D move arrow and XZ plane handle.
            Vector3 normalHandle = origin + normal * (1.425f * gizmoScale);
            Vector3 planeHandle = origin + (localBasis.X + localBasis.Z) * (0.4f * gizmoScale);

            DragGizmo(
                viewport,
                normalHandle,
                normal * 0.67f,
                () =>
                {
                    GlobalSettings.ComponentTransformSpace = TransformSpace.World;
                    AssertThat(gizmo.UseLocalSpace).IsTrue();
                }
            );
            Vector3 normalResult = before + normal * 0.75f;
            AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(normalResult)).IsTrue();
            AssertThat(gizmo.UseLocalSpace).IsFalse();
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(before)).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(normalResult)).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            DragGizmo(viewport, planeHandle, localBasis * new Vector3(0.35f, 0f, 0.67f));
            Vector3 expected = before + localBasis * new Vector3(0.25f, 0f, 0.75f);
            AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(expected)).IsTrue();
            AssertThat(app.CurrentDocument.MeshCount).IsEqual(1);

            app.SetSelectionMode(SelectionMode.Object);
            commands.Execute(
                new SelectionChangedCommand(
                    app.CurrentSession.Selection,
                    [new MeshSelectionGroup(meshId)]
                )
            );
            AssertThat(selector.Disabled).IsTrue();
            AssertThat(selector.GetItemText(selector.Selected)).IsEqual("World");
            AssertThat(gizmo.UseLocalSpace).IsFalse();
            SelectFace();
            AssertThat(selector.GetItemText(selector.Selected)).IsEqual("Local");
            AssertThat(gizmo.UseLocalSpace).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.ComponentTransformSpace = previousSpace;
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ShiftDraggingObjectTranslationDuplicatesSelectionInOneHistoryStep()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh first = PrimitiveMeshFactory.CreateBox(new(Vector3.One));
        using HalfEdgeMesh second = PrimitiveMeshFactory.CreateBox(new(new Vector3(2f, 1f, 1f)));
        try
        {
            Document document = app.CurrentDocument;
            SelectionState selection = app.CurrentSession.Selection;
            CommandStack commands = app.CurrentSession.Commands;
            Transform3D firstTransform = new(Basis.Identity, Vector3.Left * 2f);
            Transform3D secondTransform = new(
                Basis.FromScale(new Vector3(1f, 2f, 1f)),
                Vector3.Right * 2f
            );
            Guid firstId = document.AddMesh(first, firstTransform);
            Guid secondId = document.AddMesh(second, secondTransform);
            commands.Execute(new SelectionChangedCommand(selection, [new(firstId), new(secondId)]));
            SelectionState.Snapshot before = selection.Capture();
            int undoCount = commands.UndoCount;

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D world = app.GetNode<Node3D>("%World");
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;
            camera.GlobalPosition = pivot.GlobalPosition + new Vector3(4f, 6f, 3f);
            camera.LookAt(pivot.GlobalPosition);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            Vector3 origin = pivot.GlobalPosition;
            Vector3 handle =
                origin + Vector3.Right * (1.425f * GetGizmoScale(gizmo, camera, origin));
            using InputEventMouseButton button = new()
            {
                ButtonIndex = MouseButton.Left,
                ShiftPressed = true,
            };
            using InputEventMouseMotion motion = new() { ButtonMask = MouseButtonMask.Left };

            void BeginDrag()
            {
                button.Position = camera.UnprojectPosition(handle);
                button.Pressed = true;
                viewport._UnhandledInput(button);
                AssertThat(gizmo.Editing).IsTrue();
            }

            void MoveDrag(float offset)
            {
                motion.Position = camera.UnprojectPosition(handle + Vector3.Right * offset);
                button.Position = motion.Position;
                viewport._UnhandledInput(motion);
            }

            void ReleaseDrag()
            {
                button.Pressed = false;
                viewport._UnhandledInput(button);
            }

            int RenderedMeshCount() =>
                world
                    .GetChildren()
                    .OfType<MeshInstance3D>()
                    .Count(node =>
                        node.Name.ToString().StartsWith("Mesh_", StringComparison.Ordinal)
                    );

            BeginDrag();
            MoveDrag(0.05f);
            ReleaseDrag();
            AssertThat(RenderedMeshCount()).IsEqual(2);
            AssertThat(commands.UndoCount).IsEqual(undoCount);

            BeginDrag();
            MoveDrag(1.13f);
            AssertThat(RenderedMeshCount()).IsEqual(4);
            using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
            app.GetViewport().PushInput(escape);
            AssertThat(gizmo.Editing).IsFalse();
            ReleaseDrag();
            AssertThat(RenderedMeshCount()).IsEqual(2);
            AssertThat(document.MeshCount).IsEqual(2);
            AssertThat(commands.UndoCount).IsEqual(undoCount);
            AssertThat(before.Matches(selection)).IsTrue();

            BeginDrag();
            MoveDrag(1.13f);
            AssertThat(RenderedMeshCount()).IsEqual(4);
            AssertThat(document.MeshCount).IsEqual(2);
            AssertThat(before.Matches(selection)).IsTrue();
            ReleaseDrag();

            AssertThat(document.MeshCount).IsEqual(4);
            AssertThat(RenderedMeshCount()).IsEqual(4);
            AssertThat(commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(commands.NextUndo?.Name).IsEqual("Duplicate Meshes");
            AssertThat(selection.Count).IsEqual(2);
            Guid firstCopyId = selection.MeshSelections[0].MeshId;
            Guid secondCopyId = selection.MeshSelections[1].MeshId;
            AssertThat(document.GetMesh(firstCopyId) == first).IsFalse();
            AssertThat(document.GetMesh(secondCopyId) == second).IsFalse();
            AssertThat(document.GetMesh(firstCopyId).Serialize().SequenceEqual(first.Serialize()))
                .IsTrue();
            AssertThat(document.GetMesh(secondCopyId).Serialize().SequenceEqual(second.Serialize()))
                .IsTrue();
            AssertThat(document.GetMeshTransform(firstId)).IsEqual(firstTransform);
            AssertThat(document.GetMeshTransform(secondId)).IsEqual(secondTransform);
            Vector3 delta = Vector3.Right * 1.25f;
            Transform3D firstCopyTransform = firstTransform.Translated(delta);
            Transform3D secondCopyTransform = secondTransform.Translated(delta);
            AssertThat(document.GetMeshTransform(firstCopyId).IsEqualApprox(firstCopyTransform))
                .IsTrue();
            AssertThat(document.GetMeshTransform(secondCopyId).IsEqualApprox(secondCopyTransform))
                .IsTrue();

            SelectionState.Snapshot after = selection.Capture();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(document.MeshCount).IsEqual(2);
            AssertThat(before.Matches(selection)).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(document.MeshCount).IsEqual(4);
            AssertThat(after.Matches(selection)).IsTrue();
            AssertThat(document.GetMeshTransform(firstCopyId).IsEqualApprox(firstCopyTransform))
                .IsTrue();
            AssertThat(document.GetMeshTransform(secondCopyId).IsEqualApprox(secondCopyTransform))
                .IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    [RequireGodotRuntime]
    public async Task ShiftDraggingBoundaryEdgeExtrudesWithSnapping(bool useLocalSpace)
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TransformSpace previousSpace = GlobalSettings.ComponentTransformSpace;
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.ComponentTransformSpace = useLocalSpace
            ? TransformSpace.Local
            : TransformSpace.World;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = new();
        try
        {
            VertexID first = mesh.AddVertex(Vector3.Zero);
            VertexID second = mesh.AddVertex(Vector3.Right);
            VertexID third = mesh.AddVertex(Vector3.Right + Vector3.Up);
            VertexID fourth = mesh.AddVertex(Vector3.Up);
            FaceID face = mesh.AddFace([first, second, third]);
            AssertThat(mesh.AddFace([first, third, fourth]).IsValid).IsTrue();
            var edges = mesh.HalfEdges(face).GetEnumerator();
            edges.MoveNext();
            ulong boundary = mesh.GetEdge(edges.Current).Id;
            edges.MoveNext();
            edges.MoveNext();
            ulong interior = mesh.GetEdge(edges.Current).Id;

            Basis rotation = new(Vector3.Back, Mathf.Pi / 6f);
            Basis basis = rotation * Basis.FromScale(new Vector3(1.5f, 2f, 1f));
            Transform3D transform = new(basis, new Vector3(4f, 5f, 2f));
            Guid meshId = app.CurrentDocument.AddMesh(mesh, transform);
            app.SetSelectionMode(SelectionMode.Edge);
            SelectionState selection = app.CurrentSession.Selection;
            CommandStack commands = app.CurrentSession.Commands;
            commands.Execute(new SelectionChangedCommand(selection, [new(meshId, [boundary])]));
            SelectionState.Snapshot before = selection.Capture();
            int undoCount = commands.UndoCount;
            byte[] original = mesh.Serialize();

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;
            camera.GlobalPosition = pivot.GlobalPosition + new Vector3(4f, 6f, 3f);
            camera.LookAt(pivot.GlobalPosition);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            Vector3 axis = useLocalSpace ? pivot.GlobalBasis.X : Vector3.Up;
            Vector3 origin = pivot.GlobalPosition;
            Vector3 handle = origin + axis * (1.425f * GetGizmoScale(gizmo, camera, origin));
            MeshInstance3D surface = app.GetNode<MeshInstance3D>($"%World/Mesh_{meshId:N}");
            DragGizmo(
                viewport,
                handle,
                axis * 0.38f,
                shiftPressed: true,
                afterMove: () =>
                {
                    AssertThat(surface.Mesh.GetFaces().Length).IsEqual(12);
                    AssertThat(mesh.FaceCount).IsEqual(2);
                    using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
                    app.GetViewport().PushInput(escape);
                }
            );
            AssertThat(surface.Mesh.GetFaces().Length).IsEqual(6);
            AssertThat(commands.UndoCount).IsEqual(undoCount);

            DragGizmo(viewport, handle, axis * 0.38f, shiftPressed: true);
            AssertThat(commands.NextUndo?.Name).IsEqual("Extrude Edge");
            AssertThat(commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(mesh.FaceCount).IsEqual(3);
            AssertThat(mesh.VertexCount).IsEqual(6);
            AssertThat(mesh.FindTopologyError()).IsNull();
            ulong outer = selection.MeshSelections.Single().ComponentIds.Single();
            AssertThat(outer != boundary).IsTrue();
            AssertThat(mesh.GetBoundaryHalfEdge(new HalfEdgeID(outer)).IsValid).IsTrue();
            AssertThat(mesh.GetBoundaryHalfEdge(new HalfEdgeID(boundary)).IsValid).IsFalse();
            (VertexID outerFirst, VertexID outerSecond) = mesh.GetVertices(
                mesh.GetEdge(new HalfEdgeID(outer))
            );
            Vector3 center =
                (mesh.GetVertexPosition(outerFirst) + mesh.GetVertexPosition(outerSecond)) * 0.5f;
            AssertThat((transform * center).IsEqualApprox(origin + axis * 0.5f)).IsTrue();
            AssertThat(mesh.GetVertexPosition(first)).IsEqual(Vector3.Zero);
            AssertThat(mesh.GetVertexPosition(second)).IsEqual(Vector3.Right);
            byte[] after = mesh.Serialize();

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(before.Matches(selection)).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(selection.MeshSelections.Single().ComponentIds.Single()).IsEqual(outer);
            AssertThat(mesh.Serialize().SequenceEqual(after)).IsTrue();
            AssertThat(commands.Undo()).IsTrue();

            commands.Execute(
                new SelectionChangedCommand(selection, [new(meshId, [boundary, interior])])
            );
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Vector3 rejectedAxis = useLocalSpace ? pivot.GlobalBasis.X : Vector3.Up;
            Vector3 rejectedHandle =
                pivot.GlobalPosition
                + rejectedAxis * (1.425f * GetGizmoScale(gizmo, camera, pivot.GlobalPosition));
            int beforeRejectedDrag = commands.UndoCount;
            DragGizmo(viewport, rejectedHandle, rejectedAxis * 0.5f, shiftPressed: true);
            AssertThat(commands.UndoCount).IsEqual(beforeRejectedDrag);
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.ComponentTransformSpace = previousSpace;
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    [RequireGodotRuntime]
    public async Task ShiftDraggingAdjacentFacesExtrudesOneSnappedRegion(bool local)
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TransformSpace previousSpace = GlobalSettings.ComponentTransformSpace;
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.ComponentTransformSpace = local
            ? TransformSpace.Local
            : TransformSpace.World;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = new();
        try
        {
            VertexID a = mesh.AddVertex(Vector3.Zero);
            VertexID b = mesh.AddVertex(Vector3.Right);
            VertexID c = mesh.AddVertex(Vector3.Right + Vector3.Up);
            VertexID d = mesh.AddVertex(Vector3.Up);
            FaceID first = mesh.AddFace([a, b, c]);
            FaceID second = mesh.AddFace([a, c, d]);
            Basis rotation = new(Vector3.Right, Mathf.Pi / 6f);
            Transform3D transform = new(
                rotation * Basis.FromScale(new Vector3(1.5f, 2f, 1f)),
                new Vector3(4f, 5f, 2f)
            );
            Guid meshId = app.CurrentDocument.AddMesh(mesh, transform);
            app.SetSelectionMode(SelectionMode.Face);
            SelectionState selection = app.CurrentSession.Selection;
            CommandStack commands = app.CurrentSession.Commands;
            commands.Execute(
                new SelectionChangedCommand(selection, [new(meshId, [first.Value, second.Value])])
            );
            SelectionState.Snapshot before = selection.Capture();
            byte[] original = mesh.Serialize();
            int undoCount = commands.UndoCount;

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;
            camera.GlobalPosition = pivot.GlobalPosition + new Vector3(4f, 6f, 3f);
            camera.LookAt(pivot.GlobalPosition);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            Vector3 axis = local ? pivot.GlobalBasis.Y : Vector3.Back;
            Vector3 origin = pivot.GlobalPosition;
            Vector3 handle = origin + axis * (1.425f * GetGizmoScale(gizmo, camera, origin));
            MeshInstance3D surface = app.GetNode<MeshInstance3D>($"%World/Mesh_{meshId:N}");
            Vector3 ReadHighlightedCorner() =>
                transform
                * app.GetNode<MeshInstance3D>($"%World/FaceHighlights/FaceHighlight_{meshId:N}")
                    .Mesh.GetFaces()[0];
            Vector3 originalCorner = ReadHighlightedCorner();
            Vector3 targetCorner = originalCorner + axis * 0.5f;

            DragGizmo(
                viewport,
                handle,
                axis * 0.38f,
                shiftPressed: true,
                afterMove: () =>
                {
                    AssertThat(mesh.FaceCount).IsEqual(2);
                    AssertThat(surface.Mesh.GetFaces().Length).IsEqual(30);
                    AssertThat(pivot.GlobalPosition.IsEqualApprox(origin + axis * 0.5f)).IsTrue();
                    AssertThat(ReadHighlightedCorner().DistanceTo(targetCorner)).IsLess(0.0001f);
                    using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
                    app.GetViewport().PushInput(escape);
                }
            );
            AssertThat(surface.Mesh.GetFaces().Length).IsEqual(6);
            AssertThat(ReadHighlightedCorner().IsEqualApprox(originalCorner)).IsTrue();
            AssertThat(commands.UndoCount).IsEqual(undoCount);

            DragGizmo(viewport, handle, axis * 0.38f, shiftPressed: true);
            AssertThat(commands.NextUndo?.Name).IsEqual("Extrude Faces");
            AssertThat(commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(mesh.FaceCount).IsEqual(6);
            AssertThat(mesh.VertexCount).IsEqual(8);
            AssertThat(mesh.EdgeCount).IsEqual(13);
            AssertThat(mesh.FindTopologyError()).IsNull();
            AssertThat(before.Matches(selection)).IsTrue();
            AssertThat(ReadHighlightedCorner().DistanceTo(targetCorner)).IsLess(0.0001f);
            byte[] after = mesh.Serialize();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
            AssertThat(ReadHighlightedCorner().IsEqualApprox(originalCorner)).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(after)).IsTrue();
            AssertThat(ReadHighlightedCorner().DistanceTo(targetCorner)).IsLess(0.0001f);
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.ComponentTransformSpace = previousSpace;
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task OpposingLocalFacesExpandShearAndTranslate()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TransformSpace previousSpace = GlobalSettings.ComponentTransformSpace;
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.ComponentTransformSpace = TransformSpace.Local;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new(Vector3.One * 2f));
        try
        {
            Guid meshId = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            FaceID leftFace = new(4);
            FaceID rightFace = new(5);
            CommandStack commands = app.CurrentSession.Commands;
            app.SetSelectionMode(SelectionMode.Face);
            commands.Execute(
                new SelectionChangedCommand(
                    app.CurrentSession.Selection,
                    [new MeshSelectionGroup(meshId, [leftFace.Value, rightFace.Value])]
                )
            );

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;
            camera.GlobalPosition = pivot.GlobalPosition + pivot.GlobalBasis * new Vector3(4, 6, 3);
            camera.LookAt(pivot.GlobalPosition);

            Vector3[] before = Enumerable
                .Range(0, 8)
                .Select(index => mesh.GetVertexPosition(new VertexID((ulong)index)))
                .ToArray();
            AssertThat(pivot.GlobalBasis.Y.IsEqualApprox(Vector3.Left)).IsTrue();
            AssertThat(pivot.GlobalBasis.Z.IsEqualApprox(Vector3.Up)).IsTrue();

            // Exercise expansion, contraction, shear, and uniform vertical translation.
            foreach ((int axis, float sign) in new[] { (1, 1f), (1, -1f), (0, 1f), (2, 1f) })
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

                Vector3 origin = pivot.GlobalPosition;
                Vector3 direction = pivot.GlobalBasis[axis];
                float scale = GetGizmoScale(gizmo, camera, origin);
                Vector3 handle = origin + direction * (1.425f * scale);
                DragGizmo(viewport, handle, direction * (sign * 0.38f));

                Vector3 snappedOffset = direction * (sign * 0.5f);
                for (int index = 0; index < before.Length; index++)
                {
                    Vector3 offset =
                        axis == 2 || before[index].X < 0 ? snappedOffset : -snappedOffset;
                    Vector3 after = mesh.GetVertexPosition(new VertexID((ulong)index));
                    AssertThat(after.IsEqualApprox(before[index] + offset)).IsTrue();
                }

                AssertThat(commands.NextUndo?.Name).IsEqual("Translate Components");
                AssertThat(commands.Undo()).IsTrue();
                for (int index = 0; index < before.Length; index++)
                {
                    AssertThat(mesh.GetVertexPosition(new VertexID((ulong)index)))
                        .IsEqual(before[index]);
                }
            }
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.ComponentTransformSpace = previousSpace;
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task LocalEdgeAndVertexGroupsUseFirstPivotAndIndividualFrames()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TransformSpace previousSpace = GlobalSettings.ComponentTransformSpace;
        float? previousSnap = GlobalSettings.GridSnapSize;
        GlobalSettings.ComponentTransformSpace = TransformSpace.World;
        GlobalSettings.GridSnapSize = 0.25f;
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new(new Vector3(4, 2, 2)));
        try
        {
            Vector3 shear = new(1f, 0f, 0.5f);
            foreach (ulong id in new ulong[] { 2, 3, 6, 7 })
            {
                VertexID vertex = new(id);
                mesh.SetVertexPosition(vertex, mesh.GetVertexPosition(vertex) + shear);
            }

            VertexID first = new(0);
            VertexID horizontalEnd = new(1);
            VertexID otherVertex = new(2);
            VertexID slopedEnd = new(3);
            Vector3 firstPosition = mesh.GetVertexPosition(first);
            Vector3 horizontalPosition = mesh.GetVertexPosition(horizontalEnd);
            Vector3 otherPosition = mesh.GetVertexPosition(otherVertex);
            Vector3 slopedPosition = mesh.GetVertexPosition(slopedEnd);
            Vector3 slope = (Vector3.Up * 2f + shear).Normalized();
            Guid meshId = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            CommandStack commands = app.CurrentSession.Commands;
            void Select(SelectionMode mode, params ulong[] components)
            {
                app.SetSelectionMode(mode);
                commands.Execute(
                    new SelectionChangedCommand(
                        app.CurrentSession.Selection,
                        [new MeshSelectionGroup(meshId, components)]
                    )
                );
            }

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Node3D pivot = viewport.GetNode<Node3D>("TransformPivot");
            Gizmo3D gizmo = viewport.GetNode<Gizmo3D>("TransformGizmo");
            Camera3D camera = viewport.GetCamera3D();
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = 10f;

            async Task DragAlongY()
            {
                Vector3 origin = pivot.GlobalPosition;
                Basis basis = pivot.GlobalBasis;
                camera.GlobalPosition = origin + basis * new Vector3(4, 6, 3);
                camera.LookAt(origin);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                Vector3 handle = origin + basis.Y * (1.425f * GetGizmoScale(gizmo, camera, origin));
                DragGizmo(viewport, handle, basis.Y * 0.38f);
            }

            ulong GetEdgeId(VertexID destination)
            {
                foreach (HalfEdgeID halfEdge in mesh.HalfEdges(first))
                {
                    if (mesh.GetDestination(halfEdge) == destination)
                    {
                        return mesh.GetEdge(halfEdge).Id;
                    }
                }

                throw new InvalidOperationException("Box edge not found.");
            }

            Select(SelectionMode.Edge, GetEdgeId(slopedEnd), GetEdgeId(horizontalEnd));
            Vector3 center = (firstPosition + slopedPosition + horizontalPosition) / 3f;
            AssertThat(pivot.GlobalPosition.IsEqualApprox(center)).IsTrue();
            OptionButton selector = app.GetNode<OptionButton>(
                "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer/TransformSpace"
            );
            AssertThat(selector.Disabled).IsFalse();
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            AssertThat(pivot.GlobalPosition.IsEqualApprox((firstPosition + slopedPosition) * 0.5f))
                .IsTrue();
            AssertThat(pivot.GlobalBasis.Y.IsEqualApprox(slope)).IsTrue();
            Vector3 frontNormal = new Vector3(0f, 0.5f, -2f).Normalized();
            AssertThat(pivot.GlobalBasis.Z.IsEqualApprox(frontNormal)).IsTrue();

            await DragAlongY();
            AssertThat(
                    mesh.GetVertexPosition(first)
                        .IsEqualApprox(firstPosition + (slope + Vector3.Right) * 0.25f)
                )
                .IsTrue();
            AssertThat(
                    mesh.GetVertexPosition(slopedEnd).IsEqualApprox(slopedPosition + slope * 0.5f)
                )
                .IsTrue();
            AssertThat(
                    mesh.GetVertexPosition(horizontalEnd)
                        .IsEqualApprox(horizontalPosition + Vector3.Right * 0.5f)
                )
                .IsTrue();
            AssertThat(commands.Undo()).IsTrue();

            Select(SelectionMode.Vertex, first.Value, otherVertex.Value);
            AssertThat(selector.Disabled).IsFalse();
            AssertThat(selector.GetItemText(selector.Selected)).IsEqual("Local");
            AssertThat(pivot.GlobalPosition.IsEqualApprox(firstPosition)).IsTrue();
            AssertThat(pivot.GlobalBasis.Y.IsEqualApprox(slope)).IsTrue();
            Vector3 projectedSecondEdge = (
                Vector3.Back - slope * slope.Dot(Vector3.Back)
            ).Normalized();
            AssertThat(pivot.GlobalBasis.Z.IsEqualApprox(projectedSecondEdge)).IsTrue();

            await DragAlongY();
            AssertThat(mesh.GetVertexPosition(first).IsEqualApprox(firstPosition + slope * 0.5f))
                .IsTrue();
            AssertThat(
                    mesh.GetVertexPosition(otherVertex).IsEqualApprox(otherPosition - slope * 0.5f)
                )
                .IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(mesh.GetVertexPosition(first)).IsEqual(firstPosition);
            AssertThat(mesh.GetVertexPosition(otherVertex)).IsEqual(otherPosition);

            foreach (ulong id in new ulong[] { 2, 3, 6, 7 })
            {
                VertexID vertex = new(id);
                mesh.SetVertexPosition(vertex, mesh.GetVertexPosition(vertex) - shear);
            }
            app.CurrentDocument.MarkMeshGeometryDirty(meshId);
            AssertThat(pivot.GlobalBasis.Y.IsEqualApprox(Vector3.Right)).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.ComponentTransformSpace = previousSpace;
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    private static float GetGizmoScale(Gizmo3D gizmo, Camera3D camera, Vector3 origin)
    {
        float pixelsPerUnit = Mathf.Abs(
            camera.UnprojectPosition(origin + camera.GlobalBasis.Y).Y
                - camera.UnprojectPosition(origin).Y
        );
        return gizmo.Size / pixelsPerUnit;
    }

    private static void DragGizmo(
        AppSubViewport viewport,
        Vector3 handle,
        Vector3 delta,
        Action? afterPress = null,
        bool shiftPressed = false,
        Action? afterMove = null
    )
    {
        Camera3D camera = viewport.GetCamera3D();
        using InputEventMouseButton button = new()
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
            ShiftPressed = shiftPressed,
            Position = camera.UnprojectPosition(handle),
        };
        viewport._UnhandledInput(button);
        AssertThat(viewport.GetNode<Gizmo3D>("TransformGizmo").Editing).IsTrue();
        afterPress?.Invoke();
        using InputEventMouseMotion motion = new()
        {
            ButtonMask = MouseButtonMask.Left,
            Position = camera.UnprojectPosition(handle + delta),
        };
        viewport._UnhandledInput(motion);
        afterMove?.Invoke();
        button.Pressed = false;
        button.Position = motion.Position;
        viewport._UnhandledInput(button);
    }

    [TestCase(SelectionMode.Edge)]
    [TestCase(SelectionMode.Face)]
    [RequireGodotRuntime]
    public async Task RightMouseCameraLookSuspendsHoverAndSelection(SelectionMode mode)
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        new Keybindings(AppActions.All);
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        session.Document.AddMesh(mesh, Transform3D.Identity);
        session.Selection.Apply(SelectionState.Snapshot.Empty(mode));

        Node3D visualRoot = new();
        MainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document, visuals);
        TestTransformTool tool = new(
            session.Document,
            session.Commands,
            session.Selection,
            synchronizer,
            visuals
        );
        tool.Activate(viewportArea);

        int CountHighlights() =>
            mode == SelectionMode.Face
                ? (visualRoot.HasNode("FaceHighlightHover") ? 1 : 0)
                    + (visualRoot.GetNodeOrNull<Node3D>("FaceHighlights")?.GetChildCount() ?? 0)
                : visuals.ActiveComponentHighlightCount;

        try
        {
            AppSubViewport viewport = viewportArea.Viewports.Single();
            AppViewport container = viewport.GetParent<AppViewport>();
            container.Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Camera3D camera = viewport.GetCamera3D();
            camera.GlobalPosition = new Vector3(0f, 0.5f, 2f);
            camera.Rotation = Vector3.Zero;
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            float targetHeight = mode == SelectionMode.Edge ? 0.5f : 0f;
            Vector2 position = camera.UnprojectPosition(new Vector3(0f, targetHeight, 0.5f));
            using InputEventMouseMotion hover = new() { Position = position };
            using InputEventMouseButton leftClick = new()
            {
                ButtonIndex = MouseButton.Left,
                Position = position,
                Pressed = true,
            };
            using InputEventMouseButton rightClick = new()
            {
                ButtonIndex = MouseButton.Right,
                Position = position,
                Pressed = true,
            };

            viewport.PushInput(hover, inLocalCoords: true);
            AssertThat(CountHighlights()).IsEqual(1);

            container.EmitSignal(Control.SignalName.MouseExited);
            AssertThat(CountHighlights()).IsEqual(0);
            viewport.PushInput(hover, inLocalCoords: true);
            AssertThat(CountHighlights()).IsEqual(1);

            container.EmitSignal(Control.SignalName.GuiInput, rightClick);
            AssertThat(CountHighlights()).IsEqual(0);

            viewport.PushInput(hover, inLocalCoords: true);
            viewport.PushInput(leftClick, inLocalCoords: true);
            AssertThat(CountHighlights()).IsEqual(0);
            AssertThat(session.Selection.IsEmpty).IsTrue();

            rightClick.Pressed = false;
            tree.Root.EmitSignal(Window.SignalName.WindowInput, rightClick);

            viewport.PushInput(hover, inLocalCoords: true);
            AssertThat(CountHighlights()).IsEqual(1);
            viewport.PushInput(leftClick, inLocalCoords: true);
            AssertThat(session.Selection.Count).IsEqual(1);

            rightClick.Pressed = true;
            container.EmitSignal(Control.SignalName.GuiInput, rightClick);
            leftClick.Position = new Vector2(10f, 10f);
            viewport.PushInput(leftClick, inLocalCoords: true);
            AssertThat(session.Selection.Count).IsEqual(1);
            AssertThat(CountHighlights()).IsEqual(1);
        }
        finally
        {
            tool.Deactivate(viewportArea);
            synchronizer.Dispose();
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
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
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        using HalfEdgeMesh otherMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        session.Selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Vertex));
        Node3D visualRoot = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        DocumentSceneSynchronizer synchronizer = new(visualRoot, session.Document, visuals);
        TestTransformTool tool = new(
            session.Document,
            session.Commands,
            session.Selection,
            synchronizer,
            visuals
        );
        tool.Activate(viewportArea);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Guid otherMeshId = session.Document.AddMesh(
                otherMesh,
                new Transform3D(Basis.Identity, new Vector3(5f, 0f, 0f))
            );
            MultiMeshInstance3D firstEdges = visualRoot.GetNode<MultiMeshInstance3D>(
                $"MeshEdges_{meshId:N}"
            );
            string otherEdgesPath = $"MeshEdges_{otherMeshId:N}";
            AssertThat(visualRoot.HasNode(otherEdgesPath)).IsTrue();
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);

            Ray vertexRay = new(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward);
            ComponentPickQuery vertexPick = CreatePickQuery(visualRoot, vertexRay);
            Hover(tool, vertexPick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            Click(tool, vertexPick);
            Hover(
                tool,
                CreatePickQuery(visualRoot, new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward))
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Vertex);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            session.Selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Edge));
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsFalse();
            AssertThat(firstEdges.IsInsideTree()).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);

            Ray edgeRay = new(new Vector3(0f, 0.5f, 2f), Vector3.Forward);
            ComponentPickQuery edgePick = CreatePickQuery(visualRoot, edgeRay);
            Hover(tool, edgePick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            Click(tool, edgePick);
            Hover(
                tool,
                CreatePickQuery(visualRoot, new Ray(new Vector3(10f, 10f, 2f), Vector3.Forward))
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Edge);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);

            session.Selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Object));
            Hover(tool, edgePick);
            Click(tool, edgePick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Length).IsEqual(0);
            AssertThat(firstEdges.IsInsideTree()).IsTrue();
            AssertThat(visualRoot.HasNode(otherEdgesPath)).IsTrue();

            session.Selection.Apply(SelectionState.Snapshot.Empty(SelectionMode.Face));
            Hover(tool, edgePick);
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);
            AssertThat(firstEdges.IsInsideTree()).IsTrue();
            session.Document.RemoveMesh(otherMeshId);
            AssertThat(visualRoot.HasNode(otherEdgesPath)).IsFalse();
        }
        finally
        {
            tool.Deactivate(viewportArea);
            synchronizer.Dispose();
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            viewportArea.Free();
            visualRoot.Free();
        }
    }

    private static void Click(TestTransformTool tool, Ray ray, bool shiftPressed = false)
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
        Vector3 up = Mathf.Abs(direction.Dot(Vector3.Up)) > 0.99f ? Vector3.Right : Vector3.Up;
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
            DocumentSceneSynchronizer scene,
            EditorVisualService visuals
        )
            : base(document, commands, selection, scene, visuals) { }

        public void ReceiveInput(ViewportInputEvent @event)
        {
            base.OnViewportInputReceived(@event);
        }
    }

    private sealed partial class TestMainViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
