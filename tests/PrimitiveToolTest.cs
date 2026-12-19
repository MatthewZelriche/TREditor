using System;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class PrimitiveToolTest
{
    [AfterTest]
    public void RestoreGridSnap()
    {
        GlobalSettings.GridSnapSize = 0.25f;
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task BoxCreationSnapsBaseAndHeightToGrid()
    {
        DocumentMesh mesh = await CreateBox(
            0.25f,
            new Vector3(0.12f, 0f, 0.12f),
            new Vector3(0.62f, 0f, 0.88f),
            0.62f
        );

        AssertThat(mesh.Transform.Origin.IsEqualApprox(new Vector3(0.25f, 0.25f, 0.5f)))
            .IsTrue();
        AssertThat(GetDimensions(mesh.Mesh).IsEqualApprox(new Vector3(0.5f, 0.5f, 1f)))
            .IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task BoxCreationRemainsFreeformWhenGridSnapIsOff()
    {
        DocumentMesh mesh = await CreateBox(
            null,
            new Vector3(0.17f, 0f, 0.19f),
            new Vector3(0.73f, 0f, 0.91f),
            0.61f
        );

        AssertThat(mesh.Transform.Origin.IsEqualApprox(new Vector3(0.45f, 0.305f, 0.55f)))
            .IsTrue();
        AssertThat(GetDimensions(mesh.Mesh).IsEqualApprox(new Vector3(0.56f, 0.61f, 0.72f)))
            .IsTrue();
    }

    private static async Task<DocumentMesh> CreateBox(
        float? gridSnap,
        Vector3 baseAnchor,
        Vector3 baseEnd,
        float height
    )
    {
        GlobalSettings.GridSnapSize = gridSnap;
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Document document = new();
        CommandStack commands = new();
        Node3D root = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(root);
        tree.Root.AddChild(viewportArea);
        PickingService picking = new(root);
        EditorVisualService visuals = new(root, viewportArea);
        TestPrimitiveTool tool = new(document, commands, picking, visuals);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Click(tool, new Ray(baseAnchor + Vector3.Up * 10f, Vector3.Down));

            Vector3 baseDirection = new Vector3(0.2f, -1f, 0f).Normalized();
            Click(tool, new Ray(baseEnd - baseDirection * 10f, baseDirection));

            float heightPlaneX = gridSnap is { } snap
                ? Mathf.Snapped(baseEnd.X, snap)
                : baseEnd.X;
            Click(
                tool,
                new Ray(new Vector3(heightPlaneX + 5f, height, baseEnd.Z), Vector3.Left)
            );

            AssertThat(document.MeshCount).IsEqual(1);
            return document.GetMeshes().Single().Value;
        }
        finally
        {
            visuals.Dispose();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            picking.Dispose();
            viewportArea.Free();
            root.Free();
        }
    }

    private static Vector3 GetDimensions(HalfEdgeMesh mesh)
    {
        Vector3 minimum = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 maximum = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (ulong index = 0; index < 8; index++)
        {
            VertexID vertex = new(index);
            Vector3 position = mesh.GetVertexPosition(vertex);
            minimum = minimum.Min(position);
            maximum = maximum.Max(position);
        }
        return maximum - minimum;
    }

    private static void Click(TestPrimitiveTool tool, Ray ray)
    {
        using InputEventMouseButton click = new()
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
        };
        tool.ReceiveInput(new ViewportInputEvent(ray, click));
    }

    private sealed class TestPrimitiveTool : PrimitiveTool
    {
        public TestPrimitiveTool(
            Document document,
            CommandStack commands,
            PickingService picking,
            EditorVisualService editorVisuals
        )
            : base(document, commands, picking, editorVisuals) { }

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
