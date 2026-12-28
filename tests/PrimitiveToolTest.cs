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

        AssertThat(mesh.Transform.Origin.IsEqualApprox(new Vector3(0.25f, 0.25f, 0.5f))).IsTrue();
        AssertThat(GetDimensions(mesh.Mesh).IsEqualApprox(new Vector3(0.5f, 0.5f, 1f))).IsTrue();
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

        AssertThat(mesh.Transform.Origin.IsEqualApprox(new Vector3(0.45f, 0.305f, 0.55f))).IsTrue();
        AssertThat(GetDimensions(mesh.Mesh).IsEqualApprox(new Vector3(0.56f, 0.61f, 0.72f)))
            .IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task CommitSelectsOnlyThePrimitiveAndUndoRestoresThePreviewAndSelection()
    {
        GlobalSettings.GridSnapSize = null;
        using HalfEdgeMesh original = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        await using Fixture fixture = new();
        Session session = fixture.App.CurrentSession;
        Guid originalId = session.Document.AddMesh(
            original,
            new Transform3D(Basis.Identity, new Vector3(10f, 0f, 0f))
        );
        session.Selection.Apply(
            new SelectionState.Snapshot(SelectionMode.Object, [new(originalId)])
        );
        SelectionState.Snapshot previousSelection = session.Selection.Capture();
        await fixture.WaitForPhysics();
        fixture.EnterPreview();
        Ray heightRay = fixture.PlaceBase(Vector3.Zero, new Vector3(1f, 0f, 1f), 1f);
        using InputEventMouseMotion motion = new();
        fixture.Viewport.BroadcastInput(new ViewportInputEvent(heightRay, motion));

        AssertThat(session.Document.MeshCount).IsEqual(1);
        AssertThat(previousSelection.Matches(session.Selection)).IsTrue();
        AssertThat(fixture.HasMeshGhost).IsTrue();
        using InputEventKey enter = new() { Keycode = Key.Enter, Pressed = true };
        fixture.App._Input(enter);

        AssertThat(session.Document.MeshCount).IsEqual(2);
        Guid primitiveId = session
            .Document.GetMeshes()
            .Single(entry => entry.Key != originalId)
            .Key;
        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(session.Selection.MeshSelections.Single().MeshId).IsEqual(primitiveId);
        AssertThat(fixture.SidePanel.CurrentToolSettings).IsNull();
        AssertThat(fixture.HasMeshGhost).IsFalse();

        AssertThat(session.Commands.Undo()).IsTrue();
        AssertThat(session.Document.MeshCount).IsEqual(1);
        AssertThat(previousSelection.Matches(session.Selection)).IsTrue();
        AssertThat(fixture.SidePanel.CurrentToolSettings is PrimitiveToolSettings).IsTrue();
        AssertThat(fixture.HasMeshGhost).IsTrue();

        AssertThat(session.Commands.Redo()).IsTrue();
        AssertThat(session.Document.MeshCount).IsEqual(2);
        AssertThat(session.Selection.MeshSelections.Single().MeshId).IsEqual(primitiveId);

        AssertThat(session.Commands.Undo()).IsTrue();
        using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
        fixture.App._Input(escape);
        AssertThat(fixture.SidePanel.CurrentToolSettings).IsNull();
        AssertThat(fixture.HasMeshGhost).IsFalse();
        AssertThat(session.Document.MeshCount).IsEqual(1);
        AssertThat(previousSelection.Matches(session.Selection)).IsTrue();
    }

    private static async Task<DocumentMesh> CreateBox(
        float? gridSnap,
        Vector3 baseAnchor,
        Vector3 baseEnd,
        float height
    )
    {
        GlobalSettings.GridSnapSize = gridSnap;
        await using Fixture fixture = new();
        await fixture.WaitForPhysics();
        fixture.EnterPreview();
        fixture.Click(fixture.PlaceBase(baseAnchor, baseEnd, height));

        AssertThat(fixture.App.CurrentDocument.MeshCount).IsEqual(1);
        return fixture.App.CurrentDocument.GetMeshes().Single().Value;
    }

    private static Vector3 GetDimensions(HalfEdgeMesh mesh)
    {
        Vector3 minimum = new(
            float.PositiveInfinity,
            float.PositiveInfinity,
            float.PositiveInfinity
        );
        Vector3 maximum = new(
            float.NegativeInfinity,
            float.NegativeInfinity,
            float.NegativeInfinity
        );
        for (ulong index = 0; index < 8; index++)
        {
            VertexID vertex = new(index);
            Vector3 position = mesh.GetVertexPosition(vertex);
            minimum = minimum.Min(position);
            maximum = maximum.Max(position);
        }
        return maximum - minimum;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SceneTree _tree = (SceneTree)Engine.GetMainLoop();
        public App App { get; } = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        public AppViewport Viewport { get; }
        public SidePanelController SidePanel { get; }
        public bool HasMeshGhost => App.GetNode<Node3D>("%World").HasNode("MeshGhost");

        public Fixture()
        {
            _tree.Root.AddChild(App);
            MainViewportArea area = App.GetNode<MainViewportArea>("UI/MainArea/Viewport/Container");
            Viewport = (AppViewport)area.Viewports.Single().GetParent();
            SidePanel = App.GetNode<SidePanelController>("UI/MainArea/Viewport/SidePanel");
        }

        public async Task WaitForPhysics() =>
            await _tree.ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);

        public void EnterPreview()
        {
            SidePanel
                .GetNode<Button>(
                    "MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons/PrimitiveTool/Actions/Run"
                )
                .EmitSignal(Button.SignalName.Pressed);
        }

        public Ray PlaceBase(Vector3 anchor, Vector3 end, float height)
        {
            Click(new Ray(anchor + Vector3.Up * 10f, Vector3.Down));
            Vector3 direction = new Vector3(0.2f, -1f, 0f).Normalized();
            Click(new Ray(end - direction * 10f, direction));

            float heightPlaneX = GlobalSettings.GridSnapSize is { } snap
                ? Mathf.Snapped(end.X, snap)
                : end.X;
            return new Ray(new Vector3(heightPlaneX + 5f, height, end.Z), Vector3.Left);
        }

        public void Click(Ray ray)
        {
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
            };
            Viewport.BroadcastInput(new ViewportInputEvent(ray, click));
        }

        public async ValueTask DisposeAsync()
        {
            App.Free();
            await _tree.ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
        }
    }
}
