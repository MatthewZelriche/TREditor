using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Gizmo3DPlugin;
using Godot;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class TransformGizmoVisualsTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task CreatesCameraIsolatedGizmoForEachViewport()
    {
        float? previousGridSnap = GlobalSettings.GridSnapSize;
        float? previousAngleSnap = GlobalSettings.AngleSnapDegrees;
        GlobalSettings.GridSnapSize = 0.25f;
        GlobalSettings.AngleSnapDegrees = 15f;
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        TestMainViewportArea area = new();
        TilingContainerPane<AppViewport> firstPane = area.CreatePane();
        area.SetRootPane(firstPane);
        tree.Root.AddChild(area);
        ViewportVisualLayers viewportLayers = new(area);
        TransformGizmoVisuals transformGizmos = new(viewportLayers);
        transformGizmos.SetMode(TransformMode.Rotate);
        TilingContainerPane<AppViewport>? secondPane = null;
        try
        {
            Transform3D localPivot = new(new Basis(Vector3.Back, 0.5f), Vector3.One);
            transformGizmos.Show(localPivot, TransformSpace.Local);
            secondPane = area.CreatePane();
            area.InsertPaneSplit(
                firstPane,
                secondPane,
                SplitAxis.Horizontal,
                InsertPlacement.After
            );
            // Gizmo3D updates visibility in _Process, which runs after ProcessFrame.
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            AppSubViewport[] viewports = area.Viewports.ToArray();
            AssertThat(viewports.Length).IsEqual(2);
            Gizmo3D firstGizmo = viewports[0].GetNode<Gizmo3D>("TransformGizmo");
            Gizmo3D secondGizmo = viewports[1].GetNode<Gizmo3D>("TransformGizmo");
            Camera3D firstCamera = viewports[0].GetNode<Camera3D>("Camera3D");
            Camera3D secondCamera = viewports[1].GetNode<Camera3D>("Camera3D");
            bool foundFirst = viewportLayers.TryGetLayer(
                viewports[0],
                out ViewportVisualLayer? firstLayer
            );
            bool foundSecond = viewportLayers.TryGetLayer(
                viewports[1],
                out ViewportVisualLayer? secondLayer
            );

            AssertThat(foundFirst).IsTrue();
            AssertThat(foundSecond).IsTrue();
            AssertThat(firstGizmo.Layers).IsEqual(firstLayer!.LayerMask);
            AssertThat(secondGizmo.Layers).IsEqual(secondLayer!.LayerMask);
            AssertThat(firstGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Rotate);
            AssertThat(secondGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Rotate);
            AssertThat(firstGizmo.Visible).IsTrue();
            AssertThat(secondGizmo.Visible).IsTrue();
            AssertThat(firstGizmo.UseLocalSpace).IsTrue();
            AssertThat(secondGizmo.UseLocalSpace).IsTrue();
            AssertThat(firstGizmo.GlobalTransform.IsEqualApprox(localPivot)).IsTrue();
            AssertThat(secondGizmo.GlobalTransform.IsEqualApprox(localPivot)).IsTrue();

            transformGizmos.Show(Transform3D.Identity, TransformSpace.World);
            AssertThat(firstGizmo.UseLocalSpace).IsFalse();
            AssertThat(secondGizmo.UseLocalSpace).IsFalse();
            using InputEventMouseButton mouse = new() { ButtonIndex = MouseButton.Right };
            transformGizmos.HandleInput(viewports[0], mouse);
            transformGizmos.HandleInput(viewports[1], mouse);
            AssertThat(firstGizmo.Snapping).IsTrue();
            AssertThat(secondGizmo.Snapping).IsTrue();
            AssertThat(firstGizmo.RotateSnap).IsEqual(15f);
            AssertThat(secondGizmo.RotateSnap).IsEqual(15f);
            AssertThat(firstGizmo.Layers == secondGizmo.Layers).IsFalse();
            AssertThat((firstCamera.CullMask & firstGizmo.Layers) != 0).IsTrue();
            AssertThat((firstCamera.CullMask & secondGizmo.Layers) == 0).IsTrue();
            AssertThat((secondCamera.CullMask & secondGizmo.Layers) != 0).IsTrue();
            AssertThat((secondCamera.CullMask & firstGizmo.Layers) == 0).IsTrue();

            transformGizmos.SetMode(TransformMode.Scale);
            transformGizmos.HandleInput(viewports[0], mouse);
            transformGizmos.HandleInput(viewports[1], mouse);
            AssertThat(firstGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Scale);
            AssertThat(secondGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Scale);
            AssertThat(firstGizmo.Snapping).IsFalse();
            AssertThat(secondGizmo.Snapping).IsFalse();

            transformGizmos.SetMode(TransformMode.Translate);
            transformGizmos.HandleInput(viewports[0], mouse);
            transformGizmos.HandleInput(viewports[1], mouse);
            AssertThat(firstGizmo.Snapping).IsTrue();
            AssertThat(secondGizmo.Snapping).IsTrue();
            AssertThat(firstGizmo.TranslateSnap).IsEqual(0.25f);
            AssertThat(secondGizmo.TranslateSnap).IsEqual(0.25f);

            GlobalSettings.GridSnapSize = null;
            transformGizmos.HandleInput(viewports[0], mouse);
            transformGizmos.HandleInput(viewports[1], mouse);
            using InputEventKey ctrl = new() { Keycode = Key.Ctrl, Pressed = true };
            transformGizmos.HandleInput(viewports[0], ctrl);
            AssertThat(firstGizmo.Snapping).IsFalse();
            AssertThat(secondGizmo.Snapping).IsFalse();

            GlobalSettings.AngleSnapDegrees = 45f;
            transformGizmos.SetMode(TransformMode.Rotate);
            transformGizmos.HandleInput(viewports[0], mouse);
            transformGizmos.HandleInput(viewports[1], mouse);
            using InputEventKey shift = new() { Keycode = Key.Shift, Pressed = true };
            ctrl.Pressed = false;
            transformGizmos.HandleInput(viewports[0], shift);
            transformGizmos.HandleInput(viewports[0], ctrl);
            AssertThat(firstGizmo.Snapping).IsTrue();
            AssertThat(secondGizmo.Snapping).IsTrue();
            AssertThat(firstGizmo.GetRotationSnap()).IsEqual(45f);
            AssertThat(secondGizmo.RotateSnap).IsEqual(45f);

            GlobalSettings.AngleSnapDegrees = null;
            transformGizmos.HandleInput(viewports[0], mouse);
            AssertThat(firstGizmo.Snapping).IsFalse();

            TilingContainerPane<AppViewport> replacement = area.CreatePane();
            area.SetRootPane(replacement);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            AssertThat(area.Viewports.Count).IsEqual(1);
        }
        finally
        {
            transformGizmos.Dispose();
            viewportLayers.Dispose();
            firstPane.Free();
            secondPane?.Free();
            area.Free();
            GlobalSettings.GridSnapSize = previousGridSnap;
            GlobalSettings.AngleSnapDegrees = previousAngleSnap;
        }
    }

    private sealed partial class TestMainViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
