using System;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class DissolveVerticesTest
{
    [TestCase]
    public void AdjacentInteriorVerticesBecomeOneFaceAndKeepTheSurroundingEdgesAndUVs()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(new Vector3(3, 0, 0));
        VertexID c = mesh.AddVertex(new Vector3(3, 2, 0));
        VertexID d = mesh.AddVertex(new Vector3(0, 2, 0));
        VertexID first = mesh.AddVertex(new Vector3(1, 1, 0));
        VertexID second = mesh.AddVertex(new Vector3(2, 1, 0));
        VertexID outside = mesh.AddVertex(new Vector3(1, -1, 0));
        FaceID[] region =
        [
            AddMappedFace(mesh, a, b, first),
            AddMappedFace(mesh, b, second, first),
            AddMappedFace(mesh, b, c, second),
            AddMappedFace(mesh, c, d, second),
            AddMappedFace(mesh, d, first, second),
            AddMappedFace(mesh, d, a, first),
        ];
        foreach (FaceID face in region)
        {
            mesh.SetFaceMaterialId(face, 1);
        }
        FaceID neighbor = AddMappedFace(mesh, b, a, outside);
        mesh.SetFaceMaterialId(neighbor, 2);
        var corners = mesh.HalfEdges(region[0]).GetEnumerator();
        corners.MoveNext();
        HalfEdgeID shared = corners.Current;
        byte[] original = mesh.Serialize();

        MeshPatch patch = mesh.DissolveVertices([second, first]);

        FaceID dissolved = mesh.GetFace(shared);
        AssertThat(mesh.GetFaceMaterialId(dissolved) == 1).IsTrue();
        AssertThat(mesh.GetFaceMaterialId(neighbor) == 2).IsTrue();
        MeshEdge sharedEdge = mesh.GetEdge(shared);
        HalfEdgeID neighborSide = sharedEdge.First == shared ? sharedEdge.Second : sharedEdge.First;
        AssertThat(mesh.GetFace(neighborSide) == neighbor).IsTrue();
        AssertThat(mesh.VertexCount).IsEqual(5);
        AssertThat(mesh.EdgeCount).IsEqual(6);
        AssertThat(mesh.FaceCount).IsEqual(2);
        AssertThat(mesh.FindTopologyError()).IsNull();
        TriangulatedMesh quad = mesh.Triangulate(dissolved);
        AssertThat(quad.Indices.Length).IsEqual(6);
        AssertThat(quad.Vertices.SequenceEqual(new[] { a, b, c, d }.Select(mesh.GetVertexPosition)))
            .IsTrue();
        AssertThat(quad.UVs.SequenceEqual(new[] { a, b, c, d }.Select(vertex => UV(mesh, vertex))))
            .IsTrue();
        byte[] result = mesh.Serialize();
        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
        mesh.DissolveVertices([first, second]);
        AssertThat(mesh.Serialize().SequenceEqual(result)).IsTrue();
    }

    [TestCase]
    public void ARunOfBoundaryVerticesIsReplacedWithOneEdge()
    {
        using HalfEdgeMesh mesh = CreateBoundary(out VertexID[] vertices);
        mesh.DissolveVertices([vertices[2], vertices[1]]);

        AssertThat(mesh.VertexCount).IsEqual(4);
        AssertThat(mesh.EdgeCount).IsEqual(4);
        AssertThat(mesh.FaceCount).IsEqual(1);
        AssertThat(mesh.FindTopologyError()).IsNull();
        TriangulatedMesh quad = mesh.Triangulate();
        AssertThat(
                quad.Vertices.SequenceEqual(
                    new[] { vertices[0], vertices[3], vertices[4], vertices[5] }.Select(
                        mesh.GetVertexPosition
                    )
                )
            )
            .IsTrue();
        AssertThat(
                quad.UVs.SequenceEqual(
                    new[] { Vector2.Zero, new Vector2(3, 0), new Vector2(3, 2), new Vector2(0, 2) }
                )
            )
            .IsTrue();
    }

    [TestCase("Only flat")]
    [TestCase("UV seam")]
    [TestCase("material boundary")]
    public void DissolveRejectsFoldsUVSeamsAndMaterialBoundaries(string reason)
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(new Vector3(2, 0, 0));
        VertexID c = mesh.AddVertex(new Vector3(2, 2, 0));
        VertexID d = mesh.AddVertex(new Vector3(0, 2, 0));
        VertexID center = mesh.AddVertex(new Vector3(1, 1, reason == "Only flat" ? 1 : 0));
        AddMappedFace(mesh, a, b, center);
        AddMappedFace(mesh, b, c, center);
        AddMappedFace(mesh, c, d, center);
        FaceID last = mesh.AddFace(
            [d, a, center],
            [UV(mesh, d), UV(mesh, a), reason == "UV seam" ? Vector2.Zero : UV(mesh, center)]
        );
        if (reason == "material boundary")
        {
            mesh.SetFaceMaterialId(last, 1);
        }
        byte[] before = mesh.Serialize();

        try
        {
            mesh.DissolveVertices([center]);
            AssertThat(false).OverrideFailureMessage("Expected the dissolve to fail.").IsTrue();
        }
        catch (ArgumentException exception)
        {
            AssertThat(exception.Message).Contains(reason);
        }
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void AnInvalidRegionRollsBackDissolvesOnOtherMeshes()
    {
        using HalfEdgeMesh first = CreateBoundary(out VertexID[] firstVertices);
        using HalfEdgeMesh second = CreateBoundary(out VertexID[] secondVertices);
        byte[] firstBefore = first.Serialize();
        byte[] secondBefore = second.Serialize();
        Session session = new(new Document());
        Guid firstId = session.Document.AddMesh(first, Transform3D.Identity);
        Guid secondId = session.Document.AddMesh(second, Transform3D.Identity);
        session.Selection.Apply(
            new SelectionState.Snapshot(
                SelectionMode.Vertex,
                [new(firstId, [firstVertices[1].Value]), new(secondId, [secondVertices[3].Value])]
            )
        );

        try
        {
            session.Commands.Execute(
                new DissolveVerticesCommand(session.Document, session.Selection)
            );
            AssertThat(false).OverrideFailureMessage("Expected the dissolve to fail.").IsTrue();
        }
        catch (ArgumentException exception)
        {
            AssertThat(exception.Message).Contains("straight boundary");
        }
        AssertThat(session.Commands.UndoCount).IsEqual(0);
        AssertThat(session.Selection.MeshSelections.Length).IsEqual(2);
        AssertThat(first.Serialize().SequenceEqual(firstBefore)).IsTrue();
        AssertThat(second.Serialize().SequenceEqual(secondBefore)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task VertexModeShortcutAndSidebarSupportUndoAndRedo()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = CreateBoundary(out VertexID[] vertices);
        try
        {
            Session session = app.CurrentSession;
            Guid id = session.Document.AddMesh(mesh, Transform3D.Identity);
            Node tools = app.GetNode(
                "UI/MainArea/Viewport/SidePanel/MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons"
            );
            AssertThat(tools.HasNode("DissolveVerticesTool")).IsFalse();
            app.SetSelectionMode(SelectionMode.Vertex);
            Button button = tools.GetNode<Button>("DissolveVerticesTool/Actions/Run");
            ulong[] orderedSelection = [vertices[2].Value, vertices[1].Value];
            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, [new(id, orderedSelection)])
            );
            byte[] original = mesh.Serialize();

            using InputEventKey key = new() { PhysicalKeycode = Key.X, Pressed = true };
            app._Input(key);
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Dissolve Vertex");
            AssertThat(session.Selection.IsEmpty).IsTrue();
            AssertThat(mesh.VertexCount).IsEqual(4);
            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(
                    session.Selection.MeshSelections[0].ComponentIds.SequenceEqual(orderedSelection)
                )
                .IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(mesh.VertexCount).IsEqual(4);
            AssertThat(session.Commands.Undo()).IsTrue();
            button.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(mesh.VertexCount).IsEqual(4);
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static HalfEdgeMesh CreateBoundary(out VertexID[] vertices)
    {
        HalfEdgeMesh mesh = new();
        vertices =
        [
            mesh.AddVertex(Vector3.Zero),
            mesh.AddVertex(Vector3.Right),
            mesh.AddVertex(new Vector3(2, 0, 0)),
            mesh.AddVertex(new Vector3(3, 0, 0)),
            mesh.AddVertex(new Vector3(3, 2, 0)),
            mesh.AddVertex(new Vector3(0, 2, 0)),
        ];
        AddMappedFace(mesh, vertices[0], vertices[1], vertices[5]);
        AddMappedFace(mesh, vertices[1], vertices[2], vertices[3], vertices[4], vertices[5]);
        return mesh;
    }

    private static FaceID AddMappedFace(HalfEdgeMesh mesh, params VertexID[] vertices)
    {
        FaceID face = mesh.AddFace(vertices, vertices.Select(vertex => UV(mesh, vertex)).ToArray());
        AssertThat(face.IsValid).IsTrue();
        return face;
    }

    private static Vector2 UV(HalfEdgeMesh mesh, VertexID vertex)
    {
        Vector3 position = mesh.GetVertexPosition(vertex);
        return new Vector2(position.X, position.Y);
    }
}
