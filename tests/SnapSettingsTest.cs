using System.Threading.Tasks;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class SnapSettingsTest
{
    [BeforeTest]
    public void ResetSettings()
    {
        GlobalSettings.GridSnapSize = 0.25f;
        GlobalSettings.AngleSnapDegrees = 15f;
    }

    [AfterTest]
    public void RestoreSettings()
    {
        GlobalSettings.GridSnapSize = 0.25f;
        GlobalSettings.AngleSnapDegrees = 15f;
    }

    [TestCase]
    public void ProvidesLevelEditorPresets()
    {
        AssertThat(GlobalSettings.GridSnapPresets)
            .ContainsExactly(0.125f, 0.25f, 0.5f, 1f, 2f, 4f, 8f, 16f);
        AssertThat(GlobalSettings.AngleSnapPresets)
            .ContainsExactly(1f, 5f, 15f, 30f, 45f, 90f);
        AssertThat(GlobalSettings.GridSnapSize).IsEqual(0.25f);
        AssertThat(GlobalSettings.AngleSnapDegrees).IsEqual(15f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task BottomBarMenusUpdateGlobalSettings()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        SnapSettingsController controller = new();
        MenuButton gridButton = new() { Name = "GridSnap" };
        MenuButton angleButton = new() { Name = "AngleSnap" };
        controller.AddChild(gridButton);
        controller.AddChild(angleButton);
        tree.Root.AddChild(controller);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            PopupMenu gridMenu = gridButton.GetPopup();
            PopupMenu angleMenu = angleButton.GetPopup();

            AssertThat(gridButton.Text).IsEqual("Grid: 0.25");
            AssertThat(angleButton.Text).IsEqual("Angle: 15°");
            AssertThat(gridMenu.ItemCount).IsEqual(10);
            AssertThat(angleMenu.ItemCount).IsEqual(8);
            AssertThat(gridMenu.GetItemText(0)).IsEqual("Off");
            AssertThat(gridMenu.GetItemText(2)).IsEqual("0.125");
            AssertThat(gridMenu.GetItemText(9)).IsEqual("16");
            AssertThat(angleMenu.GetItemText(2)).IsEqual("1°");
            AssertThat(angleMenu.GetItemText(7)).IsEqual("90°");

            gridMenu.EmitSignal(PopupMenu.SignalName.IdPressed, 0L);
            angleMenu.EmitSignal(PopupMenu.SignalName.IdPressed, 0L);
            AssertThat(GlobalSettings.GridSnapSize.HasValue).IsFalse();
            AssertThat(GlobalSettings.AngleSnapDegrees.HasValue).IsFalse();
            AssertThat(gridButton.Text).IsEqual("Grid: Off");
            AssertThat(angleButton.Text).IsEqual("Angle: Off");

            gridMenu.EmitSignal(PopupMenu.SignalName.IdPressed, 5L);
            angleMenu.EmitSignal(PopupMenu.SignalName.IdPressed, 4L);
            AssertThat(GlobalSettings.GridSnapSize).IsEqual(2f);
            AssertThat(GlobalSettings.AngleSnapDegrees).IsEqual(30f);
            AssertThat(gridButton.Text).IsEqual("Grid: 2");
            AssertThat(angleButton.Text).IsEqual("Angle: 30°");
        }
        finally
        {
            controller.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task RenderedGridTracksLastEnabledSize()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        GridShader grid = new();
        tree.Root.AddChild(grid);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            ShaderMaterial material = (ShaderMaterial)grid.MaterialOverride;
            AssertThat(material.GetShaderParameter("grid_scale").AsSingle()).IsEqual(0.25f);

            GlobalSettings.GridSnapSize = 4f;
            AssertThat(material.GetShaderParameter("grid_scale").AsSingle()).IsEqual(4f);

            GlobalSettings.GridSnapSize = null;
            AssertThat(GlobalSettings.VisibleGridSize).IsEqual(4f);
            AssertThat(material.GetShaderParameter("grid_scale").AsSingle()).IsEqual(4f);
        }
        finally
        {
            grid.Free();
        }
    }
}
