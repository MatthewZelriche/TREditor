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
public sealed class FlipNormalsTest
{
    [TestCase]
    public void ReversesAnOpenMeshAndPreservesCornerUvsAndHandles()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(Vector3.Right);
        VertexID c = mesh.AddVertex(Vector3.Right + Vector3.Up);
        VertexID d = mesh.AddVertex(Vector3.Up);
        VertexID isolated = mesh.AddVertex(Vector3.Back);
        FaceID first = mesh.AddFace([a, b, c], [Vector2.Zero, Vector2.Right, Vector2.One]);
        FaceID second = mesh.AddFace([a, c, d], [Vector2.One, Vector2.Zero, Vector2.Down]);
        TriangulatedMesh firstBefore = mesh.Triangulate(first);
        TriangulatedMesh secondBefore = mesh.Triangulate(second);
        byte[] original = mesh.Serialize();

        MeshPatch patch = mesh.FlipNormals();

        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.IsVertexIsolated(isolated)).IsTrue();
        AssertThat(mesh.GetVertexPosition(isolated)).IsEqual(Vector3.Back);
        AssertFlippedFace(firstBefore, mesh.Triangulate(first));
        AssertFlippedFace(secondBefore, mesh.Triangulate(second));

        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
        mesh.FlipNormals();
        mesh.FlipNormals();
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SidebarFlipsMultipleSelectedObjectsInOneUndoStep()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh first = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        using HalfEdgeMesh second = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        using HalfEdgeMesh unselected = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        try
        {
            Session session = app.CurrentSession;
            Document document = session.Document;
            Transform3D offset = new(Basis.Identity, Vector3.Right * 2f);
            Guid firstId = document.AddMesh(first, Transform3D.Identity);
            Guid secondId = document.AddMesh(second, offset);
            document.AddMesh(unselected, Transform3D.Identity);
            byte[] firstBefore = first.Serialize();
            byte[] secondBefore = second.Serialize();
            byte[] unselectedBefore = unselected.Serialize();
            FaceID face = new(0);
            Vector3 normal = first.GetFaceAreaNormal(face);
            List<DocumentMeshChange> changes = [];
            document.MeshChanged += changes.Add;

            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            Node tools = sidebar.GetNode("MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons");
            Button tool = tools.GetChildren().OfType<Button>()
                .Single(button => button.Text == "Flip Normals");
            tool.EmitSignal(BaseButton.SignalName.Pressed);
            Button apply = (Button)sidebar.CurrentToolSettings!;
            AssertThat(apply.Disabled).IsTrue();
            int undoCount = session.Commands.UndoCount;
            apply.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount);

            MeshSelectionGroup[] selection = [new(firstId), new(secondId)];
            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, SelectionMode.Object, selection)
            );
            AssertThat(apply.Disabled).IsFalse();
            apply.EmitSignal(BaseButton.SignalName.Pressed);

            AssertThat(first.GetFaceAreaNormal(face)).IsEqual(-normal);
            AssertThat(second.GetFaceAreaNormal(face)).IsEqual(-normal);
            AssertThat(document.GetMeshTransform(secondId)).IsEqual(offset);
            AssertThat(session.Selection.MeshSelections.SequenceEqual(selection)).IsTrue();
            AssertThat(unselected.Serialize().SequenceEqual(unselectedBefore)).IsTrue();
            DocumentMeshChange[] expectedChanges =
            [
                new(firstId, DocumentMeshChangeKind.Geometry),
                new(secondId, DocumentMeshChangeKind.Geometry),
            ];
            AssertThat(changes.SequenceEqual(expectedChanges)).IsTrue();
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 2);
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Flip Normals");

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(first.Serialize().SequenceEqual(firstBefore)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(secondBefore)).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(first.GetFaceAreaNormal(face)).IsEqual(-normal);
            AssertThat(second.GetFaceAreaNormal(face)).IsEqual(-normal);

            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, SelectionMode.Face)
            );
            AssertThat(tools.GetChildren().OfType<Button>()
                .Any(button => button.Text == "Flip Normals")).IsFalse();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void AssertFlippedFace(TriangulatedMesh before, TriangulatedMesh after)
    {
        Vector3[] expectedVertices = [before.Vertices[0], before.Vertices[2], before.Vertices[1]];
        AssertThat(after.Vertices.SequenceEqual(expectedVertices)).IsTrue();
        AssertThat(after.UVs.SequenceEqual([before.UVs[0], before.UVs[2], before.UVs[1]])).IsTrue();
        AssertThat(after.Normals[0]).IsEqual(-before.Normals[0]);
        Vector3 a = after.Vertices[after.Indices[0]];
        Vector3 b = after.Vertices[after.Indices[1]];
        Vector3 c = after.Vertices[after.Indices[2]];
        AssertThat((b - a).Cross(c - a)).IsEqual(Vector3.Back);
    }
}
