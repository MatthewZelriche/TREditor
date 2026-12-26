using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class FillFaceTest
{
    [TestCase]
    public void FillsAConcaveLoopInItsBoundaryWinding()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices =
        [
            mesh.AddVertex(Vector3.Zero),
            mesh.AddVertex(new Vector3(3f, 0f, 0f)),
            mesh.AddVertex(new Vector3(3f, 3f, 0f)),
            mesh.AddVertex(new Vector3(1.5f, 1f, 0f)),
            mesh.AddVertex(new Vector3(0f, 3f, 0f)),
        ];
        FaceID original = mesh.AddFace(vertices);
        List<ulong> edges = [];
        foreach (HalfEdgeID halfEdge in mesh.HalfEdges(original))
        {
            edges.Add(mesh.GetEdge(halfEdge).Id);
        }
        HalfEdgeID free = mesh.GetBoundaryHalfEdge(new HalfEdgeID(edges[2]));
        byte[] before = mesh.Serialize();

        List<BoundaryFill> fills = mesh.FindBoundaryFills([edges[2], edges[0]]);
        AssertThat(fills.Count).IsEqual(1);
        MeshPatch patch = mesh.FillBoundaries(fills);
        FaceID cap = mesh.GetFace(free);
        AssertThat(cap.IsValid).IsTrue();
        AssertThat(mesh.VertexCount).IsEqual(5);
        AssertThat(mesh.EdgeCount).IsEqual(5);
        AssertThat(mesh.FaceCount).IsEqual(2);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.Triangulate(cap).Indices.Length).IsEqual(9);
        AssertThat(mesh.GetFaceAreaNormal(cap)).IsEqual(-mesh.GetFaceAreaNormal(original));
        AssertThat(mesh.FindBoundaryFills([edges[2]]).Count).IsEqual(0);

        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void SkipsABoundaryThatCannotProduceARenderableFace()
    {
        using HalfEdgeMesh mesh = new();
        VertexID first = mesh.AddVertex(Vector3.Zero);
        VertexID second = mesh.AddVertex(Vector3.Right);
        VertexID third = mesh.AddVertex(Vector3.Right * 2f);
        FaceID face = mesh.AddFace([first, second, third]);
        var edges = mesh.HalfEdges(face).GetEnumerator();
        AssertThat(edges.MoveNext()).IsTrue();

        AssertThat(mesh.FindBoundaryFills([mesh.GetEdge(edges.Current).Id]).Count).IsEqual(0);
        AssertThat(mesh.FaceCount).IsEqual(1);
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SidebarFillsOnlyTheSelectedOpeningAndSupportsUndoRedo()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        try
        {
            mesh.DeleteFaces([new FaceID(0), new FaceID(1)]);
            ulong upperFront = 0;
            ulong upperOther = 0;
            ulong lower = 0;
            ulong interior = 0;
            foreach (MeshEdge edge in mesh.Edges())
            {
                (VertexID first, VertexID second) = mesh.GetVertices(edge);
                Vector3 a = mesh.GetVertexPosition(first);
                Vector3 b = mesh.GetVertexPosition(second);
                if (a.Y != b.Y)
                {
                    interior = edge.Id;
                }
                else if (a.Y < 0f)
                {
                    lower = edge.Id;
                }
                else if (a.Z == 0.5f && b.Z == 0.5f)
                {
                    upperFront = edge.Id;
                }
                else
                {
                    upperOther = edge.Id;
                }
            }

            Session session = app.CurrentSession;
            Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
            byte[] before = mesh.Serialize();
            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            Node tools = sidebar.GetNode("MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons");
            AssertThat(tools.GetChildren().OfType<Button>().Any(button => button.Text == "Fill Face"))
                .IsFalse();

            app.SetSelectionMode(SelectionMode.Edge);
            tools.GetChildren().OfType<Button>().Single(button => button.Text == "Fill Face")
                .EmitSignal(BaseButton.SignalName.Pressed);
            Button fill = (Button)sidebar.CurrentToolSettings!;
            AssertThat(fill.Disabled).IsTrue();
            session.Commands.Execute(new SelectionChangedCommand(
                session.Selection, [new(meshId, [interior])]
            ));
            AssertThat(fill.Disabled).IsTrue();

            AppSubViewport viewport = app.GetNode<MainViewportArea>(
                "UI/MainArea/Viewport/Container"
            ).Viewports.Single();
            viewport.GetParent<AppViewport>().Stretch = false;
            viewport.Size = new Vector2I(800, 600);
            Camera3D camera = viewport.GetCamera3D();
            Vector3 midpoint = new(0f, 0.5f, 0.5f);
            camera.GlobalPosition = midpoint + new Vector3(0f, 2f, 5f);
            camera.LookAt(midpoint);
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                Position = camera.UnprojectPosition(midpoint),
            };
            viewport._UnhandledInput(click);
            AssertThat(session.Selection.MeshSelections.Single().ComponentIds.Single())
                .IsEqual(upperFront);
            AssertThat(fill.Disabled).IsFalse();

            session.Commands.Execute(new SelectionChangedCommand(
                session.Selection, [new(meshId, [upperFront, upperOther])]
            ));
            SelectionState.Snapshot selection = session.Selection.Capture();
            int undoCount = session.Commands.UndoCount;
            fill.EmitSignal(BaseButton.SignalName.Pressed);

            AssertThat(mesh.FaceCount).IsEqual(5);
            AssertThat(mesh.FindTopologyError()).IsNull();
            AssertThat(mesh.GetBoundaryHalfEdge(new HalfEdgeID(upperFront)).IsValid).IsFalse();
            AssertThat(mesh.GetBoundaryHalfEdge(new HalfEdgeID(lower)).IsValid).IsTrue();
            AssertThat(selection.Matches(session.Selection)).IsTrue();
            AssertThat(fill.Disabled).IsTrue();
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Fill Face");
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 1);
            fill.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 1);

            byte[] after = mesh.Serialize();
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
            AssertThat(fill.Disabled).IsFalse();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(after)).IsTrue();
            AssertThat(fill.Disabled).IsTrue();

            AssertThat(session.Commands.Undo()).IsTrue();
            session.Commands.Execute(new SelectionChangedCommand(
                session.Selection, [new(meshId, [upperFront, upperOther, lower])]
            ));
            fill.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(mesh.FaceCount).IsEqual(6);
            AssertThat(mesh.FindTopologyError()).IsNull();
            AssertThat(fill.Disabled).IsTrue();
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }
}
