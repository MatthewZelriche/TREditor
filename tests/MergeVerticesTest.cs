using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class MergeVerticesTest
{
    [TestCase]
    public void BridgesSelectedIslandsAndRestoresExactTopologyOnUndo()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(-2, 0, 0));
        VertexID x = mesh.AddVertex(new Vector3(-1, -1, 0));
        VertexID b = mesh.AddVertex(Vector3.Zero);
        VertexID shared = mesh.AddVertex(new Vector3(-1, 1, 0));
        VertexID z = mesh.AddVertex(new Vector3(1, -1, 0));
        VertexID target = mesh.AddVertex(new Vector3(2, 0, 0));
        VertexID w = mesh.AddVertex(new Vector3(1, 1, 0));
        mesh.AddFace([a, x, b, shared]);
        mesh.AddFace([shared, b, z, target, w]);
        byte[] before = mesh.Serialize();

        MeshPatch patch = mesh.MergeVertices([a, b, target], target, Vector3.Zero);

        AssertThat(mesh.VertexCount).IsEqual(5);
        AssertThat(mesh.ContainsVertex(a)).IsFalse();
        AssertThat(mesh.ContainsVertex(b)).IsFalse();
        AssertThat(mesh.GetVertexPosition(target)).IsEqual(Vector3.Zero);
        AssertThat(mesh.FindTopologyError()).IsNull();
        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void MergingEveryVertexOfAFaceLeavesTheTargetIsolated()
    {
        using HalfEdgeMesh mesh = CreateQuad(out VertexID[] vertices);
        VertexID target = vertices[^1];
        Vector3 centroid = new(1, 1, 0);

        mesh.MergeVertices(vertices, target, centroid);

        AssertThat(mesh.VertexCount).IsEqual(1);
        AssertThat(mesh.IsVertexIsolated(target)).IsTrue();
        AssertThat(mesh.GetVertexPosition(target)).IsEqual(centroid);
        AssertThat(mesh.FindTopologyError()).IsNull();
    }

    [TestCase]
    public void AnUnbridgeableIslandRollsBackAnEarlierFaceSplit()
    {
        using HalfEdgeMesh mesh = CreateQuad(out VertexID[] vertices);
        VertexID isolated = mesh.AddVertex(new Vector3(4, 0, 0));
        byte[] before = mesh.Serialize();

        try
        {
            mesh.MergeVertices([vertices[0], isolated, vertices[2]], vertices[2], Vector3.Zero);
            AssertThat(false).OverrideFailureMessage("Expected the merge to fail.").IsTrue();
        }
        catch (ArgumentException exception)
        {
            AssertThat(exception.Message).Contains("cannot be connected");
        }
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void ACollapseThatWouldCreateDuplicateEdgesIsRejected()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(Vector3.Right);
        VertexID c = mesh.AddVertex(Vector3.Up);
        VertexID d = mesh.AddVertex(Vector3.Back);
        VertexID e = mesh.AddVertex(Vector3.Right + Vector3.Back);
        VertexID f = mesh.AddVertex(Vector3.Up + Vector3.Back);
        AssertThat(mesh.AddFace([a, b, e, d]).IsValid).IsTrue();
        AssertThat(mesh.AddFace([b, c, f, e]).IsValid).IsTrue();
        AssertThat(mesh.AddFace([c, a, d, f]).IsValid).IsTrue();
        byte[] before = mesh.Serialize();

        try
        {
            mesh.MergeVertices([a, b], a, Vector3.Zero);
            AssertThat(false).OverrideFailureMessage("Expected the merge to fail.").IsTrue();
        }
        catch (ArgumentException exception)
        {
            AssertThat(exception.Message).Contains("duplicate edges");
        }
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SidebarMergeRestoresOrderedSelectionAndComposesWithTranslationUndo()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        string optionsPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        app.ToolPreferences = new ToolPreferences(optionsPath);
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = CreateQuad(out VertexID[] vertices);
        try
        {
            Session session = app.CurrentSession;
            Guid id = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            using InputEventKey mergeKey = new() { PhysicalKeycode = Key.M, Pressed = true };
            Label toast = app.GetNode<Label>(
                "UI/MainArea/Viewport/Container/ToolFailureToast/Panel/Message"
            );
            app._Input(mergeKey);
            AssertThat(toast.IsVisibleInTree()).IsFalse();
            app.SetSelectionMode(SelectionMode.Vertex);
            SidePanelController sidePanel = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            Node row = sidePanel.GetNode(
                "MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons/MergeVerticesTool"
            );
            Button merge = row.GetNode<Button>("Actions/Run");
            AssertThat(merge.Text).IsEqual("Merge Vertices [M]");
            Button toggle = row.GetNode<Button>("Actions/Options");
            Control settings = row.GetNode<Control>("MergeVerticesSettings");
            OptionButton position = settings.GetNode<OptionButton>("Position");
            Control nextRow = row.GetParent().GetNode<Control>("TransformTool");
            AssertThat(position.GetItemText(position.Selected)).IsEqual("Last Selected");
            AssertThat(settings.Visible).IsFalse();
            using InputEventKey shiftM = new()
            {
                PhysicalKeycode = Key.M,
                ShiftPressed = true,
                Pressed = true,
            };
            app._Input(shiftM);
            AssertThat(settings.Visible).IsFalse();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            float collapsedRowY = nextRow.Position.Y;
            toggle.ButtonPressed = true;
            AssertThat(settings.Visible).IsTrue();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            AssertThat(nextRow.Position.Y > collapsedRowY).IsTrue();
            toggle.ButtonPressed = false;
            AssertThat(settings.Visible).IsFalse();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            AssertThat(nextRow.Position.Y).IsEqual(collapsedRowY);
            toggle.ButtonPressed = true;

            session.Commands.Execute(
                new SelectionChangedCommand(
                    session.Selection,
                    [new MeshSelectionGroup(id, [vertices[0].Value])]
                )
            );
            int invalidUndoCount = session.Commands.UndoCount;
            merge.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(toast.IsVisibleInTree()).IsTrue();
            AssertThat(toast.Text).IsEqual("Select at least one more vertex from the same mesh.");
            app._Input(mergeKey);
            AssertThat(toast.IsVisibleInTree()).IsTrue();
            AssertThat(session.Commands.UndoCount).IsEqual(invalidUndoCount);

            VertexID first = vertices[1];
            VertexID last = vertices[0];
            ulong[] ordered = [first.Value, last.Value];
            Vector3 firstPosition = mesh.GetVertexPosition(first);
            Vector3 lastPosition = mesh.GetVertexPosition(last);
            session.Commands.Execute(
                new SelectionChangedCommand(
                    session.Selection,
                    [new MeshSelectionGroup(id, ordered)]
                )
            );
            AssertThat(settings.Visible).IsTrue();
            int undoCount = session.Commands.UndoCount;
            merge.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(sidePanel.CurrentToolSettings is null).IsTrue();
            AssertThat(toast.IsVisibleInTree()).IsFalse();
            AssertThat(mesh.ContainsVertex(first)).IsFalse();
            AssertThat(mesh.GetVertexPosition(last)).IsEqual(lastPosition);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Single())
                .IsEqual(last.Value);
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Merge Vertices");

            session.Commands.Execute(
                new TransformComponentsCommand(
                    app.CurrentDocument,
                    [new ComponentVertexChange(id, last, new Vector3(3, 0, 0))]
                )
            );
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.SequenceEqual(ordered))
                .IsTrue();
            AssertThat(mesh.ContainsVertex(first)).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(mesh.GetVertexPosition(last)).IsEqual(new Vector3(3, 0, 0));
            session.Commands.Undo();
            session.Commands.Undo();

            position.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
            AssertThat(
                    new ToolPreferences(optionsPath).MergePosition == VertexMergePosition.Centroid
                )
                .IsTrue();
            app._Input(mergeKey);
            AssertThat(mesh.GetVertexPosition(last)).IsEqual((firstPosition + lastPosition) / 2f);
            session.Commands.Undo();

            position.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(mesh.GetVertexPosition(last)).IsEqual((firstPosition + lastPosition) / 2f);
            AssertThat(session.Commands.Undo()).IsTrue();
            merge.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(mesh.ContainsVertex(last)).IsFalse();
            AssertThat(mesh.GetVertexPosition(first)).IsEqual(firstPosition);

            session.Commands.Undo();
            session.Commands.Execute(
                new SelectionChangedCommand(
                    session.Selection,
                    [new MeshSelectionGroup(id, vertices.Select(vertex => vertex.Value))]
                )
            );
            merge.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(mesh.VertexCount).IsEqual(1);

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                    "UI/MainArea/Viewport/Container"
                )
                .Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Camera3D camera = viewport.GetCamera3D();
            camera.GlobalPosition = Vector3.Back * 5f;
            camera.LookAt(Vector3.Zero);
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            session.Commands.Execute(new SelectionChangedCommand(session.Selection, []));
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                Position = camera.UnprojectPosition(Vector3.Zero),
            };
            viewport._UnhandledInput(click);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds.Single())
                .IsEqual(vertices[0].Value);
        }
        finally
        {
            File.Delete(optionsPath);
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static HalfEdgeMesh CreateQuad(out VertexID[] vertices)
    {
        HalfEdgeMesh mesh = new();
        vertices =
        [
            mesh.AddVertex(Vector3.Zero),
            mesh.AddVertex(new Vector3(2, 0, 0)),
            mesh.AddVertex(new Vector3(2, 2, 0)),
            mesh.AddVertex(new Vector3(0, 2, 0)),
        ];
        mesh.AddFace(vertices);
        return mesh;
    }
}
