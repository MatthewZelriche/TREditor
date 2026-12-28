using System;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class BridgeEdgesTest
{
    [TestCase(false)]
    [TestCase(true)]
    public void AdjacentEdgesBuildOneTriangleAndReuseAnAvailableThirdEdge(bool thirdEdgeExists)
    {
        using HalfEdgeMesh mesh = MakeCorner(thirdEdgeExists, out ulong[] selection);
        byte[] before = mesh.Serialize();
        int edges = mesh.EdgeCount;
        int faces = mesh.FaceCount;

        VertexID[][] bridge = FindBridge(mesh, selection);
        AssertThat(bridge.Length).IsEqual(1);
        AssertThat(bridge[0].Length).IsEqual(3);
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
        using MeshRecording recording = mesh.BeginBridge(bridge);
        MeshPatch patch = recording.Commit();

        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.VertexCount).IsEqual(4);
        AssertThat(mesh.EdgeCount).IsEqual(edges + (thirdEdgeExists ? 0 : 1));
        AssertThat(mesh.FaceCount).IsEqual(faces + 1);
        AssertThat(CountBoundaryEdges(mesh)).IsEqual(thirdEdgeExists ? 0 : 3);
        mesh.Revert(patch);
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void RejectsATriangleOverlappingAnExistingFace()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(Vector3.Right);
        VertexID c = mesh.AddVertex(Vector3.Up);
        mesh.AddFace([a, b, c]);
        ulong[] selection = [FindEdge(mesh, a, b), FindEdge(mesh, b, c)];
        byte[] before = mesh.Serialize();

        AssertThat(mesh.FindBridge(selection, out VertexID[][]? bridge)).IsNotNull();
        AssertThat(bridge is null).IsTrue();
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void RejectsAnOccupiedThirdEdge()
    {
        using HalfEdgeMesh mesh = MakeCorner(true, out ulong[] selection);
        MeshEdge aToB = mesh.GetEdge(new HalfEdgeID(selection[1]));
        MeshEdge bToC = mesh.GetEdge(new HalfEdgeID(selection[0]));
        (VertexID a, VertexID b) = mesh.GetVertices(aToB);
        (VertexID first, VertexID second) = mesh.GetVertices(bToC);
        if (a == first || a == second)
        {
            (a, b) = (b, a);
        }
        VertexID c = first == b ? second : first;
        FaceID blocking = mesh.AddFace([c, a, mesh.AddVertex(Vector3.Back * 2)]);
        AssertThat(blocking.IsValid).IsTrue();
        byte[] before = mesh.Serialize();

        AssertThat(mesh.FindBridge(selection, out VertexID[][]? bridge)).IsNotNull();
        AssertThat(bridge is null).IsTrue();
        AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
    }

    [TestCase]
    public void OppositeEdgesOfOneHoleReuseBothEndConnectors()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        mesh.DeleteFaces([new FaceID(0)]);
        ulong[] selected = new ulong[2];
        int boundaryIndex = 0;
        foreach (MeshEdge edge in mesh.Edges())
        {
            if (mesh.GetBoundaryHalfEdge(edge.First).IsValid)
            {
                (VertexID a, VertexID b) = mesh.GetVertices(edge);
                if (mesh.GetVertexPosition(a).X == mesh.GetVertexPosition(b).X)
                {
                    selected[boundaryIndex++] = edge.Id;
                }
            }
        }
        AssertThat(boundaryIndex).IsEqual(2);
        int edgeCount = mesh.EdgeCount;
        VertexID[][] bridge = FindBridge(mesh, selected);
        AssertThat(bridge.Length).IsEqual(1);
        AssertThat(bridge[0].Length).IsEqual(4);
        using MeshRecording recording = mesh.BeginBridge(bridge);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.EdgeCount).IsEqual(edgeCount);
        AssertThat(CountBoundaryEdges(mesh)).IsEqual(0);
    }

    [TestCase]
    public void UnequalChainsUseBothSides()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new(-1, 0, 0));
        VertexID b = mesh.AddVertex(new(1, 0, 0));
        VertexID c = mesh.AddVertex(new(-1, 1, 0));
        VertexID d = mesh.AddVertex(new(0, 1, 0));
        VertexID e = mesh.AddVertex(new(1, 1, 0));
        mesh.AddFace([b, a, mesh.AddVertex(new(0, -1, 0))]);
        mesh.AddFace([c, d, e, mesh.AddVertex(new(0, 2, 0))]);

        VertexID[][] bridge = FindBridge(
            mesh,
            [FindEdge(mesh, a, b), FindEdge(mesh, c, d), FindEdge(mesh, d, e)]
        );
        AssertThat(bridge.Select(face => face.Length).Order().SequenceEqual([3, 4])).IsTrue();
        using MeshRecording recording = mesh.BeginBridge(bridge);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.FaceCount).IsEqual(4);
    }

    [TestCase]
    public void OppositeRimsCloseWithAQuadBand()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] lower =
        [
            mesh.AddVertex(new(-1, -1, 0)),
            mesh.AddVertex(new(1, -1, 0)),
            mesh.AddVertex(new(1, 1, 0)),
            mesh.AddVertex(new(-1, 1, 0)),
        ];
        VertexID[] upper = lower
            .Reverse()
            .Select(vertex => mesh.AddVertex(mesh.GetVertexPosition(vertex) + Vector3.Back))
            .ToArray();
        mesh.AddFace(lower);
        mesh.AddFace(upper);
        ulong[] selection = lower
            .Select((vertex, i) => FindEdge(mesh, vertex, lower[(i + 1) % 4]))
            .Concat(upper.Select((vertex, i) => FindEdge(mesh, vertex, upper[(i + 1) % 4])))
            .ToArray();

        VertexID[][] bridge = FindBridge(mesh, selection);
        AssertThat(bridge.Length).IsEqual(4);
        AssertThat(bridge.All(face => face.Length == 4)).IsTrue();
        foreach (VertexID[] face in bridge)
        {
            for (int i = 0; i < face.Length; i++)
            {
                Vector3 a = mesh.GetVertexPosition(face[i]);
                Vector3 b = mesh.GetVertexPosition(face[(i + 1) % face.Length]);
                if (a.Z != b.Z)
                {
                    AssertThat(a.X).IsEqual(b.X);
                    AssertThat(a.Y).IsEqual(b.Y);
                }
            }
        }
        using MeshRecording recording = mesh.BeginBridge(bridge);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(CountBoundaryEdges(mesh)).IsEqual(0);
        AssertThat(mesh.FaceCount).IsEqual(6);
    }

    [TestCase(false)]
    [TestCase(true)]
    [RequireGodotRuntime]
    public async Task AppliesTheSharedCornerImmediatelyWithOneUndoStep(bool fromSidebar)
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = MakeCorner(false, out ulong[] selection);
        try
        {
            Session session = app.CurrentSession;
            Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
            byte[] before = mesh.Serialize();
            app.SetSelectionMode(SelectionMode.Edge);
            session.Commands.Execute(
                new SelectionChangedCommand(session.Selection, [new(meshId, selection)])
            );
            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            Node tool = SidebarTool(sidebar);
            AssertThat(tool.HasNode("Actions/Options")).IsFalse();
            Button run = tool.GetNode<Button>("Actions/Run");
            int undoCount = session.Commands.UndoCount;
            SelectionState.Snapshot originalSelection = session.Selection.Capture();
            if (fromSidebar)
            {
                run.EmitSignal(BaseButton.SignalName.Pressed);
            }
            else
            {
                using InputEventKey input = new()
                {
                    Keycode = Key.J,
                    PhysicalKeycode = Key.J,
                    Pressed = true,
                };
                app._Input(input);
            }
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Bridge Edges");
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(mesh.FaceCount).IsEqual(3);
            AssertThat(originalSelection.Matches(session.Selection)).IsTrue();
            byte[] after = mesh.Serialize();

            run.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(session.Commands.UndoCount).IsEqual(undoCount + 1);

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
            AssertThat(session.Commands.Redo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(after)).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SharedChainPrefersTheMidpointAndFallsBackIfItWouldOverlap(bool concave)
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(Vector3.Right);
        VertexID c = mesh.AddVertex(concave ? new(0.3f, 0.2f, 0) : new(1.2f, 0.1f, 0));
        VertexID d = mesh.AddVertex(Vector3.Up * 3);
        VertexID tip = mesh.AddVertex(new(0.2f, 1, -1));
        mesh.AddFace([b, a, tip]);
        mesh.AddFace([c, b, tip]);
        mesh.AddFace([d, c, tip]);
        mesh.AddFace([a, d, tip]);
        ulong[] selection = [FindEdge(mesh, a, b), FindEdge(mesh, b, c), FindEdge(mesh, c, d)];

        // C is closest to the halfway point in both chains. Its B–D diagonal
        // falls outside the hole when C is a concave corner.
        VertexID[] diagonal = concave ? [a, c] : [b, d];
        VertexID[][] bridge = FindBridge(mesh, selection);
        AssertThat(bridge.Length).IsEqual(2);
        AssertThat(bridge.All(face => face.Length == 3 && diagonal.All(face.Contains))).IsTrue();

        using MeshRecording recording = mesh.BeginBridge(bridge);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(CountBoundaryEdges(mesh)).IsEqual(0);
    }

    private static Node SidebarTool(SidePanelController sidebar) =>
        sidebar.GetNode(
            "MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons/BridgeEdgesTool"
        );

    private static HalfEdgeMesh MakeCorner(bool thirdEdgeExists, out ulong[] selection)
    {
        HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(new(2, 0, 0));
        VertexID c = mesh.AddVertex(new(2, 1, 0));
        VertexID d = mesh.AddVertex(new(3, -1, thirdEdgeExists ? 1 : 0));
        mesh.AddFace([b, a, d]);
        mesh.AddFace([c, b, d]);
        if (thirdEdgeExists)
        {
            mesh.AddFace([a, c, d]);
        }
        selection = [FindEdge(mesh, b, c), FindEdge(mesh, a, b)];
        return mesh;
    }

    private static VertexID[][] FindBridge(HalfEdgeMesh mesh, ulong[] selection)
    {
        string? error = mesh.FindBridge(selection, out VertexID[][]? bridge);
        AssertThat(error).IsNull();
        return bridge!;
    }

    private static ulong FindEdge(HalfEdgeMesh mesh, VertexID a, VertexID b)
    {
        foreach (MeshEdge edge in mesh.Edges())
        {
            (VertexID first, VertexID second) = mesh.GetVertices(edge);
            if ((first == a && second == b) || (first == b && second == a))
            {
                return edge.Id;
            }
        }
        throw new InvalidOperationException("Expected edge was missing.");
    }

    private static int CountBoundaryEdges(HalfEdgeMesh mesh)
    {
        int count = 0;
        foreach (MeshEdge edge in mesh.Edges())
        {
            if (mesh.GetBoundaryHalfEdge(edge.First).IsValid)
            {
                count++;
            }
        }
        return count;
    }
}
