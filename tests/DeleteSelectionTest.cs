using System;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class DeleteSelectionTest
{
    [TestCase]
    public void DeletingAdjacentVerticesRemovesIncidentEdgesAndFaces()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        var edges = mesh.Edges().GetEnumerator();
        edges.MoveNext();
        (VertexID first, VertexID second) = mesh.GetVertices(edges.Current);
        byte[] original = mesh.Serialize();

        MeshPatch patch = mesh.DeleteVertices([first, second]);

        AssertThat(mesh.VertexCount).IsEqual(6);
        AssertThat(mesh.FaceCount).IsEqual(2);
        AssertThat(CountEdges(mesh)).IsEqual(7);
        AssertThat(mesh.ContainsVertex(first)).IsFalse();
        AssertThat(mesh.ContainsVertex(second)).IsFalse();
        AssertThat(mesh.FindTopologyError()).IsNull();
        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
    }

    [TestCase]
    public void DeletingAnEdgeRemovesBothAdjacentFacesAndKeepsOtherEdges()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        var edges = mesh.Edges().GetEnumerator();
        edges.MoveNext();
        MeshEdge edge = edges.Current;
        byte[] original = mesh.Serialize();

        MeshPatch patch = mesh.DeleteEdges([edge.First, edge.Second]);

        AssertThat(mesh.VertexCount).IsEqual(8);
        AssertThat(mesh.FaceCount).IsEqual(4);
        AssertThat(CountEdges(mesh)).IsEqual(11);
        AssertThat(mesh.FindTopologyError()).IsNull();
        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
    }

    [TestCase]
    public void DeletingTheOnlyFaceKeepsReusableEdgesAndVertices()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices =
        [
            mesh.AddVertex(Vector3.Zero),
            mesh.AddVertex(Vector3.Right),
            mesh.AddVertex(Vector3.Up),
        ];
        FaceID face = mesh.AddFace(vertices);
        byte[] original = mesh.Serialize();

        MeshPatch patch = mesh.DeleteFaces([face]);

        AssertThat(mesh.FaceCount).IsEqual(0);
        AssertThat(mesh.VertexCount).IsEqual(3);
        AssertThat(CountEdges(mesh)).IsEqual(3);
        AssertThat(mesh.FindTopologyError()).IsNull();
        using HalfEdgeMesh loaded = HalfEdgeMesh.Deserialize(mesh.Serialize());
        VertexID[] loadedVertices =
        [
            loaded.GetVertexAt(0),
            loaded.GetVertexAt(1),
            loaded.GetVertexAt(2),
        ];
        AssertThat(loaded.AddFace(loadedVertices).IsValid).IsTrue();
        AssertThat(CountEdges(loaded)).IsEqual(3);
        AssertThat(loaded.FindTopologyError()).IsNull();

        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task DeleteShortcutSupportsRebindingAndRestoresObjectsOnUndo()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh first = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        using HalfEdgeMesh second = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        KeybindAction action = AppActions.Delete;
        Keybindings bindings = new([action]);
        try
        {
            Session session = app.CurrentSession;
            Transform3D transform = new(Basis.Identity, Vector3.Right);
            Guid firstId = session.Document.AddMesh(first, Transform3D.Identity);
            Guid secondId = session.Document.AddMesh(second, transform);
            session.Selection.Apply(
                new SelectionState.Snapshot(
                    SelectionMode.Object,
                    new MeshSelectionGroup[] { new(firstId), new(secondId) }
                )
            );
            using InputEventKey delete = new() { PhysicalKeycode = Key.Delete, Pressed = true };
            app._Input(delete);

            AssertThat(session.Document.MeshCount).IsEqual(0);
            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(session.Commands.UndoCount).IsEqual(1);
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(ReferenceEquals(session.Document.GetMesh(firstId), first)).IsTrue();
            AssertThat(ReferenceEquals(session.Document.GetMesh(secondId), second)).IsTrue();
            AssertThat(session.Document.GetMeshTransform(secondId)).IsEqual(transform);
            AssertThat(
                    session
                        .Selection.MeshSelections.Select(group => group.MeshId)
                        .SequenceEqual([firstId, secondId])
                )
                .IsTrue();

            using InputEventKey rebound = new() { PhysicalKeycode = Key.F8 };
            bindings.SetBinding(AppActions.Delete.Id, rebound);
            app._Input(delete);
            AssertThat(session.Document.MeshCount).IsEqual(2);
            using InputEventKey press = new() { PhysicalKeycode = Key.F8, Pressed = true };
            app._Input(press);
            AssertThat(session.Document.MeshCount).IsEqual(0);
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(session.Document.MeshCount).IsEqual(0);
        }
        finally
        {
            bindings.ResetToDefaults();
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static int CountEdges(HalfEdgeMesh mesh)
    {
        int count = 0;
        foreach (MeshEdge _ in mesh.Edges())
        {
            count++;
        }
        return count;
    }
}
