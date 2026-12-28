using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class InteractivePreviewToolTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task LocksSelectionAndRestoresTheSameVisitThroughHistory()
    {
        await using Fixture fixture = new();
        CommandStack commands = fixture.App.CurrentSession.Commands;
        SelectionState selection = fixture.App.CurrentSession.Selection;
        SelectionState.Snapshot selected = selection.Capture();
        fixture.EnterPreview();
        InteractivePreviewSession firstVisit = fixture.Preview.PreviewSession;
        int undoCount = commands.UndoCount;

        AssertThat(fixture.Visuals.ActiveComponentHighlightCount).IsEqual(0);
        AssertThat(fixture.Scene.Picking.ComponentPickingEnabled).IsFalse();

        Button face = fixture.App.GetNode<Button>(
            "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer/Face"
        );
        AssertThat(face.Disabled).IsTrue();
        face.EmitSignal(Button.SignalName.Pressed);
        AssertThat(face.ButtonPressed).IsFalse();
        fixture.App._Input(
            new InputEventAction { Action = AppActions.SelectionVertex.Id, Pressed = true }
        );
        MainViewportArea viewport = fixture.App.GetNode<MainViewportArea>(
            "UI/MainArea/Viewport/Container"
        );
        AppViewport pane = (AppViewport)viewport.Viewports.Single().GetParent();
        pane.BroadcastInput(
            new ViewportInputEvent(
                new Ray(Vector3.Zero, Vector3.Up),
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }
            )
        );
        AssertThat(selected.Matches(selection)).IsTrue();
        AssertThat(commands.UndoCount).IsEqual(undoCount);

        fixture.Preview.HasLocalUndo = true;
        AssertThat(commands.Undo()).IsTrue();
        AssertThat(commands.UndoCount).IsEqual(undoCount);
        AssertThat(commands.Redo()).IsTrue();
        AssertThat(commands.RedoCount).IsEqual(0);
        fixture.Preview.HasLocalUndo = false;

        AssertThat(commands.Undo()).IsTrue();
        AssertThat(fixture.Position).IsEqual(fixture.OriginalPosition);
        AssertThat(fixture.Scene.Picking.ComponentPickingEnabled).IsTrue();
        AssertThat(fixture.Visuals.ActiveComponentHighlightCount).IsEqual(1);
        AssertThat(face.Disabled).IsFalse();
        AssertThat(commands.Redo()).IsTrue();
        AssertThat(ReferenceEquals(fixture.Preview.PreviewSession, firstVisit)).IsTrue();

        fixture.App._Input(new InputEventKey { Keycode = Key.Enter, Pressed = true });
        AssertThat(fixture.Preview.ApplyRequests).IsEqual(1);
        fixture.App._Input(new InputEventKey { Keycode = Key.Escape, Pressed = true });
        AssertThat(fixture.Position).IsEqual(fixture.OriginalPosition);

        fixture.EnterPreview();
        AssertThat(ReferenceEquals(fixture.Preview.PreviewSession, firstVisit)).IsFalse();
        AssertThat(commands.Undo()).IsTrue();
        AssertThat(commands.Undo()).IsTrue();
        AssertThat(ReferenceEquals(fixture.Preview.PreviewSession, firstVisit)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SuppressesSavingAndRollsBackOnDocumentReplacementAndShutdown()
    {
        await using Fixture fixture = new();
        string originalPath = Path.GetTempFileName();
        string newPath = originalPath + ".treditor";
        try
        {
            FileMenuController menu = fixture.App.GetNode<FileMenuController>(
                "UI/TitleBarArea/MenuBar/File"
            );
            FileDialog dialog = menu.GetNode<FileDialog>("SaveDocumentDialog");
            fixture.EnterPreview();
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(2));
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(3));
            fixture.App.SaveDocument(newPath);
            AssertThat(dialog.Visible).IsFalse();
            AssertThat(File.Exists(newPath)).IsFalse();
            AssertThat(fixture.App.CurrentDocumentPath).IsNull();

            fixture.Preview.RequestCancel();
            fixture.App.SaveDocument(originalPath);
            byte[] saved = File.ReadAllBytes(originalPath);
            Transform3D edited = new(Basis.Identity, Vector3.One);
            fixture.App.CurrentDocument.SetMeshTransform(fixture.MeshId, edited);
            fixture.EnterPreview();
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(2));
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(3));
            fixture.App.SaveDocument(newPath);
            AssertThat(dialog.Visible).IsFalse();
            AssertThat(File.Exists(newPath)).IsFalse();
            AssertThat(fixture.App.CurrentDocumentPath).IsEqual(originalPath);
            AssertThat(File.ReadAllBytes(originalPath).SequenceEqual(saved)).IsTrue();

            fixture.Preview.RequestCancel();
            fixture.App.SaveDocument(originalPath);
            AssertThat(File.ReadAllBytes(originalPath).SequenceEqual(saved)).IsFalse();

            fixture.EnterPreview();
            fixture.App.NewDocument();
            AssertThat(fixture.Position).IsEqual(fixture.OriginalPosition);
            AssertThat(fixture.Preview.HasRecording).IsFalse();
            AssertThat(fixture.App.CurrentDocument.MeshCount).IsEqual(0);

            fixture.RegisterPreview();
            fixture.EnterPreview();
            fixture.App.GetParent().RemoveChild(fixture.App);
            AssertThat(fixture.Position).IsEqual(fixture.OriginalPosition);
            AssertThat(fixture.Preview.HasRecording).IsFalse();
        }
        finally
        {
            File.Delete(originalPath);
            File.Delete(newPath);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ReleasesTheRecordingBeforeAnUnrelatedMeshCommand()
    {
        await using Fixture fixture = new();
        fixture.EnterPreview();
        InteractivePreviewSession visit = fixture.Preview.PreviewSession;
        CommandStack commands = fixture.App.CurrentSession.Commands;

        commands.Execute(new FlipNormalsCommand(fixture.App.CurrentDocument, [fixture.MeshId]));

        AssertThat(fixture.Preview.HasRecording).IsFalse();
        AssertThat(fixture.Position).IsEqual(fixture.OriginalPosition);
        AssertThat(commands.Undo()).IsTrue();
        AssertThat(fixture.Preview.HasRecording).IsFalse();
        AssertThat(commands.Undo()).IsTrue();
        AssertThat(ReferenceEquals(fixture.Preview.PreviewSession, visit)).IsTrue();
        AssertThat(fixture.Preview.HasRecording).IsTrue();
        AssertThat(commands.Redo()).IsTrue();
        AssertThat(commands.Redo()).IsTrue();
        AssertThat(fixture.Preview.HasRecording).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ApplySelectsTheToolResultAndUndoRestoresTheInputSelection()
    {
        await using Fixture fixture = new();
        CommandStack commands = fixture.App.CurrentSession.Commands;
        SelectionState selection = fixture.App.CurrentSession.Selection;
        SelectionState.Snapshot originalSelection = selection.Capture();
        fixture.Preview.SelectNewVertex = true;
        fixture.EnterPreview();
        int beforeApply = commands.UndoCount;
        fixture.App.CurrentDocument.MeshChanged += _ =>
        {
            AssertThat(selection.Mode).IsEqual(SelectionMode.Vertex);
            AssertThat(selection.MeshSelections.Single().ComponentIds.Single())
                .IsEqual(fixture.Preview.ResultVertex.Value);
        };

        using InputEventKey enter = new() { Keycode = Key.Enter, Pressed = true };
        fixture.App._Input(enter);
        AssertThat(commands.UndoCount).IsEqual(beforeApply + 1);
        AssertThat(fixture.Preview.HasRecording).IsFalse();
        AssertThat(selection.Mode).IsEqual(SelectionMode.Vertex);
        AssertThat(fixture.ResultVertexPosition).IsEqual(Vector3.Up);

        AssertThat(commands.Undo()).IsTrue();
        AssertThat(fixture.Preview.HasRecording).IsTrue();
        AssertThat(originalSelection.Matches(selection)).IsTrue();

        AssertThat(commands.Redo()).IsTrue();
        AssertThat(fixture.Preview.HasRecording).IsFalse();
        AssertThat(fixture.Preview.AppliedSelectionRequests).IsEqual(2);
        AssertThat(selection.Mode).IsEqual(SelectionMode.Vertex);
        AssertThat(selection.MeshSelections.Single().ComponentIds.Single())
            .IsEqual(fixture.Preview.ResultVertex.Value);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly HalfEdgeMesh _mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        private readonly VertexID _vertex;

        public App App { get; } = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        public TestPreview Preview { get; private set; } = null!;
        public EditorVisualService Visuals => GetField<EditorVisualService>(App, "_editorVisuals");
        public DocumentSceneSynchronizer Scene =>
            GetField<DocumentSceneSynchronizer>(App, "_documentSceneSynchronizer");
        public Guid MeshId { get; private set; }
        public Vector3 Position => _mesh.GetVertexPosition(_vertex);
        public Vector3 ResultVertexPosition => _mesh.GetVertexPosition(Preview.ResultVertex);
        public Vector3 OriginalPosition { get; }

        public Fixture()
        {
            _vertex = _mesh.GetVertexAt(0);
            OriginalPosition = Position;
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(App);
            RegisterPreview();
        }

        public void RegisterPreview()
        {
            ToolController tools = GetField<ToolController>(App, "_tools");
            ToolRegistry registry = GetField<ToolRegistry>(tools, "_registry");
            MeshId = App.CurrentDocument.AddMesh(_mesh, Transform3D.Identity);
            Preview = new TestPreview(
                App.CurrentSession,
                Scene,
                Visuals,
                tools,
                _mesh,
                MeshId,
                _vertex
            );
            registry.Register(() => Preview);
            App.SetSelectionMode(SelectionMode.Edge);
            var edges = _mesh.Edges().GetEnumerator();
            edges.MoveNext();
            ulong edge = edges.Current.Id;
            App.CurrentSession.Commands.Execute(
                new SelectionChangedCommand(
                    App.CurrentSession.Selection,
                    [new MeshSelectionGroup(MeshId, [edge])]
                )
            );
        }

        public void EnterPreview()
        {
            VBoxContainer buttons = App.GetNode<VBoxContainer>(
                "UI/MainArea/Viewport/SidePanel/MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons"
            );
            buttons
                .GetNode<Button>("TestPreview/Actions/Run")
                .EmitSignal(Button.SignalName.Pressed);
            AssertThat(Preview.HasRecording).IsTrue();
        }

        public async ValueTask DisposeAsync()
        {
            App.Free();
            _mesh.Dispose();
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        // The fixture registers the opt-in tool into the live editor.
        private static T GetField<T>(object instance, string name) =>
            (T)
                instance
                    .GetType()
                    .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(instance)!;
    }

    private sealed class TestPreview(
        Session session,
        DocumentSceneSynchronizer scene,
        EditorVisualService visuals,
        ToolController tools,
        HalfEdgeMesh mesh,
        Guid meshId,
        VertexID vertex
    ) : InteractivePreviewTool(session, visuals)
    {
        private sealed class Visit : InteractivePreviewSession;

        private MeshRecording? _recording;

        public override string Name => "Test Preview";
        public override SelectionMode SupportedModes => SelectionMode.Edge;
        public bool HasRecording => _recording?.IsActive == true;
        public int ApplyRequests { get; private set; }
        public bool SelectNewVertex { get; set; }
        public VertexID ResultVertex { get; private set; }
        public int AppliedSelectionRequests { get; private set; }
        public bool HasLocalUndo { get; set; }
        private bool _hasLocalRedo;

        public void RequestCancel() => CancelPreview();

        protected override InteractivePreviewSession CreatePreviewSession() => new Visit();

        protected override void OnPreviewActivated()
        {
            _recording = mesh.BeginRecording();
            EditGeometry();
            scene.ShowGeometryPreview(meshId, mesh);
        }

        protected override void ApplyPreview()
        {
            ApplyRequests++;
            if (SelectNewVertex)
            {
                Session.Commands.Execute(new TestApplyCommand(tools, this));
            }
        }

        internal override SelectionState.Snapshot GetAppliedSelection(
            InteractivePreviewSession visit,
            SelectionState.Snapshot originalSelection
        )
        {
            AppliedSelectionRequests++;
            return new SelectionState.Snapshot(
                SelectionMode.Vertex,
                [new(meshId, [ResultVertex.Value])]
            );
        }

        private void EditGeometry()
        {
            mesh.SetVertexPosition(vertex, mesh.GetVertexPosition(vertex) + Vector3.Up * 0.2f);
            if (SelectNewVertex)
            {
                ResultVertex = mesh.AddVertex(Vector3.Up);
            }
        }

        private MeshPatch CommitGeometry()
        {
            MeshPatch patch = _recording!.Commit();
            _recording = null;
            return patch;
        }

        private void RevertGeometry(MeshPatch patch) => mesh.Revert(patch);

        private MeshPatch ReplayGeometry()
        {
            _recording?.Rollback();
            _recording = mesh.BeginRecording();
            EditGeometry();
            return CommitGeometry();
        }

        private void PublishGeometry() => Session.Document.MarkMeshGeometryDirty(meshId);

        protected override void RollbackPreview()
        {
            _recording?.Dispose();
            _recording = null;
            scene.ClearGeometryPreview(meshId);
        }

        internal override bool TryUndoPreview()
        {
            _hasLocalRedo = HasLocalUndo;
            HasLocalUndo = false;
            return _hasLocalRedo;
        }

        internal override bool TryRedoPreview()
        {
            HasLocalUndo = _hasLocalRedo;
            _hasLocalRedo = false;
            return HasLocalUndo;
        }

        private sealed class TestApplyCommand(ToolController tools, TestPreview tool)
            : ApplyInteractivePreviewCommand(tools, tool, tool.PreviewSession)
        {
            private MeshPatch? _patch;

            public override string Name => "Apply Test Preview";

            protected override void CommitPreviewGeometry() => _patch = tool.CommitGeometry();

            protected override void RevertAppliedGeometry() => tool.RevertGeometry(_patch!);

            protected override void ReplayAppliedGeometry() => _patch = tool.ReplayGeometry();

            protected override void PublishCommittedGeometry() => tool.PublishGeometry();
        }
    }
}
