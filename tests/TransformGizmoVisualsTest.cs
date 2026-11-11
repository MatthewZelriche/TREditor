using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using Gizmo3DPlugin;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class TransformGizmoVisualsTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task CreatesCameraIsolatedGizmoForEachViewport()
    {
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
            secondPane = area.CreatePane();
            area.InsertPaneSplit(
                firstPane,
                secondPane,
                SplitAxis.Horizontal,
                InsertPlacement.After
            );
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
            AssertThat(firstGizmo.Layers == secondGizmo.Layers).IsFalse();
            AssertThat((firstCamera.CullMask & firstGizmo.Layers) != 0).IsTrue();
            AssertThat((firstCamera.CullMask & secondGizmo.Layers) == 0).IsTrue();
            AssertThat((secondCamera.CullMask & secondGizmo.Layers) != 0).IsTrue();
            AssertThat((secondCamera.CullMask & firstGizmo.Layers) == 0).IsTrue();

            transformGizmos.SetMode(TransformMode.Scale);
            AssertThat(firstGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Scale);
            AssertThat(secondGizmo.Mode).IsEqual(Gizmo3D.ToolMode.Scale);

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
        }
    }

    private sealed partial class TestMainViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
