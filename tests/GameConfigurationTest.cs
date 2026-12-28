using System.IO;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class GameConfigurationTest
{
    [TestCase]
    public void CatalogUsesStableRelativeKeysAndReportsAMissingFolder()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_texture_catalog_");
        try
        {
            string root = temp.CreateSubdirectory("textures").FullName;
            Directory.CreateDirectory(Path.Combine(root, "walls"));
            File.WriteAllText(Path.Combine(root, "tile.PNG"), string.Empty);
            File.WriteAllText(Path.Combine(root, "walls", "tile.PNG"), string.Empty);
            File.WriteAllText(Path.Combine(root, "walls", "floor.JPEG"), string.Empty);
            File.WriteAllText(Path.Combine(root, "walls", "ceiling.webp"), string.Empty);
            File.WriteAllText(Path.Combine(root, "ignore.txt"), string.Empty);

            TextureCatalog catalog = new();
            catalog.Rescan(string.Empty);
            AssertThat(catalog.Status == TextureCatalogStatus.Unset).IsTrue();
            catalog.Rescan(root);
            AssertThat(catalog.Status == TextureCatalogStatus.Ready).IsTrue();
            AssertThat(catalog.Entries.Keys)
                .ContainsExactly(
                    "tile.PNG",
                    "walls/ceiling.webp",
                    "walls/floor.JPEG",
                    "walls/tile.PNG"
                );
            AssertThat(catalog.Entries["walls/tile.PNG"].Filename).IsEqual("tile.PNG");

            string movedRoot = Path.Combine(temp.FullName, "moved");
            Directory.Move(root, movedRoot);
            catalog.Rescan(root);
            AssertThat(catalog.Status == TextureCatalogStatus.Missing).IsTrue();
            AssertThat(catalog.Entries.Count).IsEqual(0);

            catalog.Rescan(movedRoot);
            AssertThat(catalog.Status == TextureCatalogStatus.Ready).IsTrue();
            AssertThat(catalog.Entries.Count).IsEqual(4);
            AssertThat(catalog.Entries["walls/tile.PNG"].BaseColorPath)
                .IsEqual(Path.Combine(movedRoot, "walls", "tile.PNG"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void FailedSaveKeepsThePreviousConfiguration()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_game_config_");
        try
        {
            string configPath = Path.Combine(temp.FullName, "preferences.cfg");
            string original = Path.Combine(temp.FullName, "original");
            GameConfigurationPreferences preferences = new(configPath);
            AssertThat(preferences.SaveTextureDirectory(original) is null).IsTrue();

            string backup = Path.Combine(temp.FullName, "backup.cfg");
            File.Move(configPath, backup);
            Directory.CreateDirectory(configPath);

            int changes = 0;
            preferences.Changed += () => changes++;
            AssertThat(preferences.Save(Path.Combine(temp.FullName, "other"), "godot") is null)
                .IsFalse();
            AssertThat(preferences.Current.TextureDirectory).IsEqual(original);
            AssertThat(preferences.Current.ExportPluginId).IsEqual(ExportPluginRegistry.NoneId);
            AssertThat(changes).IsEqual(0);
            AssertThat(Directory.GetFileSystemEntries(temp.FullName).Length).IsEqual(2);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PreferencesWindowAppliesAndReloadsTheChosenFolder()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_preferences_window_");
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        try
        {
            string configPath = Path.Combine(temp.FullName, "preferences.cfg");
            string textures = temp.CreateSubdirectory("textures").FullName;
            File.WriteAllText(Path.Combine(textures, "tile.jpg"), string.Empty);
            app.GameConfigurationPreferences = new GameConfigurationPreferences(configPath);
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            tree.Root.AddChild(app);

            PopupMenu menu = app.GetNode<PopupMenu>("UI/TitleBarArea/MenuBar/Settings");
            PopupMenu fileMenu = app.GetNode<PopupMenu>("UI/TitleBarArea/MenuBar/File");
            int exportIndex = fileMenu.GetItemIndex(5);
            PreferencesWindow window = app.GetNode<PreferencesWindow>("PreferencesWindow");
            Button close = window.GetNode<Button>("Layout/TitleBar/Contents/Buttons/Close");
            Button save = window.GetNode<Button>("%Save");
            LineEdit field = window.GetNode<LineEdit>("%TextureDirectory");
            OptionButton exporter = window.GetNode<OptionButton>("%ExportPlugin");
            FileDialog picker = window.GetNode<FileDialog>("DirectoryPicker");

            AssertThat(menu.IsItemDisabled(menu.GetItemIndex(1))).IsFalse();
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, 1);
            AssertThat(window.Visible && window.Borderless && window.ForceNative).IsTrue();
            AssertThat(window.GetNode<Label>("Layout/TitleBar/Contents/Title").Text)
                .IsEqual("Settings");
            Control windowButtons = window.GetNode<Control>("Layout/TitleBar/Contents/Buttons");
            AssertThat(windowButtons.GetNode<Button>("Minimize").Visible).IsFalse();
            AssertThat(windowButtons.GetNode<Button>("Maximize").Visible).IsFalse();
            AssertThat(close.Visible).IsTrue();
            AssertThat(window.GetNode<ItemList>("%Sections").IsSelected(0)).IsTrue();
            AssertThat(window.GetNodeOrNull<WindowResizeFrame>("WindowResizeFrame") is not null)
                .IsTrue();
            AssertThat(picker.FileMode).IsEqual(FileDialog.FileModeEnum.OpenDir);
            AssertThat(picker.Access).IsEqual(FileDialog.AccessEnum.Filesystem);
            AssertThat(fileMenu.GetItemText(exportIndex)).IsEqual("Export...");
            AssertThat(fileMenu.IsItemDisabled(exportIndex)).IsTrue();
            AssertThat(exporter.GetItemText(exporter.Selected)).IsEqual("None");

            picker.EmitSignal(FileDialog.SignalName.DirSelected, textures);
            AssertThat(field.Text).IsEqual(textures);
            AssertThat(app.GameConfigurationPreferences.Current.TextureDirectory).IsEmpty();
            close.EmitSignal(Button.SignalName.Pressed);
            AssertThat(window.Visible).IsFalse();

            menu.EmitSignal(PopupMenu.SignalName.IdPressed, 1);
            AssertThat(field.Text).IsEmpty();
            picker.EmitSignal(FileDialog.SignalName.DirSelected, textures);
            picker.EmitSignal(FileDialog.SignalName.Canceled);
            AssertThat(field.Text).IsEqual(textures);
            exporter.Select(1);
            exporter.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
            AssertThat(fileMenu.IsItemDisabled(exportIndex)).IsTrue();
            save.EmitSignal(Button.SignalName.Pressed);

            GameConfiguration saved = new GameConfigurationPreferences(configPath).Current;
            AssertThat(saved.TextureDirectory).IsEqual(textures);
            AssertThat(saved.ExportPluginId).IsEqual("godot");
            AssertThat(fileMenu.IsItemDisabled(exportIndex)).IsFalse();
            AssertThat(app.TextureCatalog.Entries.Count).IsEqual(1);
            AssertThat(window.GetNode<Label>("%Status").Text).IsEqual("1 image file found.");
            FileDialog exportDialog = fileMenu.GetNode<FileDialog>("ExportDocumentDialog");
            fileMenu.EmitSignal(PopupMenu.SignalName.IdPressed, 5);
            AssertThat(exportDialog.FileMode).IsEqual(FileDialog.FileModeEnum.SaveFile);
            AssertThat(exportDialog.CurrentFile).IsEqual("Untitled.tscn");
            AssertThat(exportDialog.Filters).ContainsExactly("*.tscn;Godot Scene");
            exportDialog.Hide();

            ScrollContainer scroll = window.GetNode<ScrollContainer>(
                "Layout/Body/Columns/Settings/Inset/Scroll"
            );
            scroll
                .GetNode<Control>("GameConfiguration")
                .AddChild(new Control { CustomMinimumSize = new Vector2(0, 1000) });
            window.Size = window.MinSize;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            AssertThat(scroll.GetVScrollBar().Visible).IsTrue();
            AssertThat(save.GetGlobalRect().End.Y).IsEqual(window.Size.Y - 12f);
        }
        finally
        {
            app.Free();
            temp.Delete(recursive: true);
        }
    }
}
