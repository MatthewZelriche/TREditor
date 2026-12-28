using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;
using File = System.IO.File;

namespace TREditor.Tests;

[TestSuite]
public sealed class TextureToolTest
{
    private const string SidebarPath = "UI/MainArea/Viewport/SidePanel";
    private const string RowsPath =
        SidebarPath + "/MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons";
    private const string BrowsePath = "TextureTool/TextureSettings/Controls/BrowseTextures";

    [TestCase]
    [RequireGodotRuntime]
    public async Task ChoosesTexturesInTheCustomWindowAndKeepsChoiceAcrossToolHistory()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_texture_browser_");
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        try
        {
            const int unreadableItem = 0;
            const int firstItem = 1;
            const int secondItem = 2;
            DirectoryInfo textures = temp.CreateSubdirectory("textures");
            DirectoryInfo first = textures.CreateSubdirectory("first");
            DirectoryInfo second = textures.CreateSubdirectory("second");
            using Image image = Image.CreateEmpty(8, 4, false, Image.Format.Rgba8);
            image.Fill(Colors.Orange);
            AssertThat(image.SavePng(Path.Combine(first.FullName, "tile.png"))).IsEqual(Error.Ok);
            image.Fill(Colors.Blue);
            string secondFile = Path.Combine(second.FullName, "tile.png");
            AssertThat(image.SavePng(secondFile)).IsEqual(Error.Ok);
            for (int i = 0; i < 32; i++)
            {
                File.Copy(secondFile, Path.Combine(textures.FullName, $"tile{i:D2}.png"));
            }
            File.WriteAllText(Path.Combine(textures.FullName, "00-unreadable.png"), "invalid PNG");

            app.GameConfigurationPreferences = new GameConfigurationPreferences(
                Path.Combine(temp.FullName, "preferences.cfg")
            );
            AssertThat(
                    app.GameConfigurationPreferences.SaveTextureDirectory(textures.FullName) is null
                )
                .IsTrue();
            tree.Root.AddChild(app);
            VBoxContainer rows = app.GetNode<VBoxContainer>(RowsPath);
            AssertThat(rows.HasNode("TextureTool")).IsFalse();
            app.SetSelectionMode(SelectionMode.Face);
            AssertThat(rows.GetChild(-1).Name.ToString()).IsEqual("TextureTool");
            string[] otherNames = rows.GetChildren()
                .SkipLast(1)
                .Select(row => row.GetNode<Button>("Actions/Run").Text)
                .ToArray();
            AssertThat(otherNames)
                .ContainsExactly(otherNames.Order(StringComparer.OrdinalIgnoreCase).ToArray());
            Press(rows, "TextureTool/Actions/Run");
            await WaitUntil(
                tree,
                () => app.CurrentSession.ActiveTextureKey is not null,
                "The initial active texture was not selected."
            );
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("first/tile.png");

            CheckBox asOne = rows.GetNode<CheckBox>(
                "TextureTool/TextureSettings/Controls/TreatFacesAsOne"
            );
            AssertThat(
                    asOne.Visible
                        && asOne.Disabled
                        && !asOne.ButtonPressed
                        && asOne.FocusMode == Control.FocusModeEnum.None
                )
                .IsTrue();
            SidePanelController sidebar = app.GetNode<SidePanelController>(SidebarPath);
            AssertThat(sidebar.CurrentToolSettings?.GetParent() == rows.GetNode("TextureTool"))
                .IsTrue();

            TextureBrowserWindow browser = app.GetNode<TextureBrowserWindow>(
                "TextureBrowserWindow"
            );
            Press(rows, BrowsePath);
            AssertThat(
                    browser.Visible
                        && browser.Borderless
                        && browser.ForceNative
                        && browser.Transient
                        && browser.Exclusive
                        && !browser.Unresizable
                )
                .IsTrue();
            AssertThat(browser.GetNode("Layout/TitleBar") is TitleBar).IsTrue();
            AssertThat(browser.GetNode("WindowResizeFrame") is WindowResizeFrame).IsTrue();
            ItemList list = browser.GetNode<ItemList>("%Textures");
            AssertThat(list.IconMode).IsEqual(ItemList.IconModeEnum.Top);
            AssertThat(list.GetItemText(firstItem)).IsEqual(list.GetItemText(secondItem));
            AssertThat(list.GetItemTooltip(firstItem)).IsEqual("first/tile.png");
            AssertThat(list.GetItemTooltip(secondItem)).IsEqual("second/tile.png");
            AssertThat(list.IsSelected(firstItem)).IsTrue();
            Texture2D placeholder = list.GetItemIcon(list.ItemCount - 1);
            await WaitUntil(
                tree,
                () => list.GetItemIcon(secondItem) != placeholder,
                "Initial thumbnails did not load."
            );
            if (DisplayServer.GetName() != "headless")
            {
                using Image thumbnail = list.GetItemIcon(secondItem).GetImage();
                Vector2I center = thumbnail.GetSize() / 2;
                AssertThat(thumbnail.GetPixel(center.X, 0).A).IsEqual(0f);
                AssertThat(thumbnail.GetPixelv(center)).IsEqual(Colors.Blue);
            }
            AssertThat(list.GetItemIcon(list.ItemCount - 1) == placeholder).IsTrue();
            ScrollBar scrollBar = list.GetVScrollBar();
            AssertThat(scrollBar.Visible).IsTrue();
            scrollBar.Value = scrollBar.MaxValue;
            await WaitUntil(
                tree,
                () => list.GetItemIcon(list.ItemCount - 1) != placeholder,
                "Thumbnails did not load after scrolling."
            );
            Select(list, unreadableItem);
            AssertThat(browser.GetNode<Label>("%Status").Text).Contains("could not be read");
            AssertThat(browser.GetNode<Button>("%Choose").Disabled).IsTrue();

            CommandStack commands = app.CurrentSession.Commands;
            AssertThat(commands.NextUndoName).IsEqual("Switch to Texture");
            Select(list, secondItem);
            Press(browser, "%Choose");
            AssertThat(browser.Visible).IsFalse();
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("second/tile.png");
            AssertThat(commands.NextUndoName).IsEqual("Switch to Texture");
            AssertThat(
                    rows.GetNode<TextureRect>(
                        "TextureTool/TextureSettings/Controls/MaterialPreview"
                    ).Texture
                        is not null
                )
                .IsTrue();

            Press(rows, BrowsePath);
            AssertThat(list.IsSelected(secondItem)).IsTrue();
            Select(list, firstItem);
            Press(browser, "Layout/TitleBar/Contents/Buttons/Close");
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("second/tile.png");

            Press(rows, BrowsePath);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            list.ForceUpdateListSize();
            Vector2 firstItemPosition =
                list.GetGlobalRect().Position + list.GetItemRect(firstItem).GetCenter();
            using InputEventMouseButton doubleClick = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                DoubleClick = true,
                Position = firstItemPosition,
                GlobalPosition = firstItemPosition,
            };
            browser.PushInput(doubleClick, inLocalCoords: true);
            await WaitUntil(
                tree,
                () => !browser.Visible,
                "Activating an item did not confirm the choice."
            );
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("first/tile.png");

            Press(rows, "TransformTool/Actions/Run");
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings?.GetParent() == rows.GetNode("TextureTool"))
                .IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            app.SetSelectionMode(SelectionMode.Edge);
            AssertThat(rows.HasNode("TextureTool")).IsFalse();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(rows.GetChild(-1).Name.ToString()).IsEqual("TextureTool");
            AssertThat(
                    rows.GetNode<Label>(
                        "TextureTool/TextureSettings/Controls/MaterialName"
                    ).TooltipText
                )
                .IsEqual("first/tile.png");
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(rows.HasNode("TextureTool")).IsFalse();

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(
                    app.GameConfigurationPreferences.SaveTextureDirectory(
                        Path.Combine(temp.FullName, "missing")
                    )
                        is null
                )
                .IsTrue();
            Press(rows, BrowsePath);
            AssertThat(browser.GetNode<Label>("%Status").Text).Contains("missing");
            AssertThat(browser.GetNode<Button>("%Choose").Disabled).IsTrue();
            Press(browser, "%OpenPreferences");
            AssertThat(browser.Visible).IsFalse();
            AssertThat(app.GetNode<PreferencesWindow>("PreferencesWindow").Visible).IsTrue();
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("first/tile.png");
        }
        finally
        {
            app.Free();
            temp.Delete(recursive: true);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SelectsAndHighlightsFacesWithoutEditingTheMesh()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_texture_selection_");
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        app.GameConfigurationPreferences = new GameConfigurationPreferences(
            Path.Combine(temp.FullName, "preferences.cfg")
        );
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        tree.Root.AddChild(app);
        try
        {
            Guid meshId = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            app.SetSelectionMode(SelectionMode.Face);
            VBoxContainer rows = app.GetNode<VBoxContainer>(RowsPath);
            Press(rows, "TextureTool/Actions/Run");
            MainViewportArea area = app.GetNode<MainViewportArea>("UI/MainArea/Viewport/Container");
            AppSubViewport source = area.Viewports.First();
            AppViewport pane = (AppViewport)source.GetParent();
            Node3D world = app.GetNode<Node3D>("%World");

            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray front = new(new Vector3(0, 0, 2), Vector3.Forward);
            Ray side = new(new Vector3(2, 0, 0), Vector3.Left);
            using InputEventMouseMotion motion = new();
            pane.BroadcastInput(new ViewportInputEvent(front, motion, source));
            AssertThat(world.HasNode("FaceHighlightHover")).IsTrue();

            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
            };
            pane.BroadcastInput(new ViewportInputEvent(front, click, source));
            SelectionState selection = app.CurrentSession.Selection;
            AssertThat(selection.Count).IsEqual(1);
            AssertThat(world.HasNode($"FaceHighlights/FaceHighlight_{meshId:N}")).IsTrue();
            AssertThat(world.HasNode("FaceHighlightHover")).IsFalse();

            int undoCount = app.CurrentSession.Commands.UndoCount;
            click.CtrlPressed = true;
            pane.BroadcastInput(new ViewportInputEvent(side, click, source));
            AssertThat(selection.Count).IsEqual(1);
            AssertThat(app.CurrentSession.Commands.UndoCount).IsEqual(undoCount);
            click.CtrlPressed = false;

            Press(rows, BrowsePath);
            click.ShiftPressed = true;
            pane.BroadcastInput(new ViewportInputEvent(side, click, source));
            AssertThat(selection.Count).IsEqual(1);
            TextureBrowserWindow browser = app.GetNode<TextureBrowserWindow>(
                "TextureBrowserWindow"
            );
            AssertThat(browser.GetNode<Label>("%Status").Text).Contains("Set a texture folder");
            using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
            browser.EmitSignal(Window.SignalName.WindowInput, escape);
            AssertThat(browser.Visible).IsFalse();

            pane.BroadcastInput(new ViewportInputEvent(side, click, source));
            AssertThat(selection.Count).IsEqual(2);
            AssertThat(app.CurrentSession.Commands.Undo()).IsTrue();
            AssertThat(selection.Count).IsEqual(1);
            AssertThat(app.CurrentSession.Commands.Redo()).IsTrue();
            AssertThat(selection.Count).IsEqual(2);
            foreach (FaceID face in mesh.Faces())
            {
                AssertThat(mesh.GetFaceMaterialId(face)).IsEqual(MaterialTable.DefaultMaterialId);
            }
        }
        finally
        {
            app.Free();
            temp.Delete(recursive: true);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task CtrlClickPaintsTheSelectionAcrossMeshesInOneUndoStep()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_texture_paint_");
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0, 0, 0));
        VertexID b = mesh.AddVertex(new Vector3(1, 0, 0));
        VertexID c = mesh.AddVertex(new Vector3(1, 1, 0));
        VertexID d = mesh.AddVertex(new Vector3(0, 1, 0));
        VertexID e = mesh.AddVertex(new Vector3(2, 0, 0));
        VertexID f = mesh.AddVertex(new Vector3(2, 1, 0));
        FaceID first = mesh.AddFace([a, b, c, d]);
        FaceID second = mesh.AddFace([b, e, f, c], [new(-2, 0), new(3, 0), new(3, 2), new(-2, 2)]);
        Vector2[] originalUVs = mesh.Triangulate(second).UVs;
        using HalfEdgeMesh other = mesh.Copy();

        try
        {
            string folder = temp.CreateSubdirectory("textures").FullName;
            using Image image = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            image.Fill(Colors.Blue);
            AssertThat(image.SavePng(Path.Combine(folder, "blue.png"))).IsEqual(Error.Ok);
            image.Fill(Colors.Red);
            AssertThat(image.SavePng(Path.Combine(folder, "red.png"))).IsEqual(Error.Ok);
            app.GameConfigurationPreferences = new GameConfigurationPreferences(
                Path.Combine(temp.FullName, "preferences.cfg")
            );
            AssertThat(app.GameConfigurationPreferences.SaveTextureDirectory(folder)).IsNull();
            tree.Root.AddChild(app);

            Document document = app.CurrentDocument;
            Guid meshId = document.AddMesh(mesh, Transform3D.Identity);
            Guid otherId = document.AddMesh(
                other,
                new Transform3D(Basis.Identity, new Vector3(4, 0, 0))
            );
            List<DocumentMeshChange> changes = [];
            document.MeshChanged += changes.Add;
            app.SetSelectionMode(SelectionMode.Face);
            VBoxContainer rows = app.GetNode<VBoxContainer>(RowsPath);
            Press(rows, "TextureTool/Actions/Run");
            await WaitUntil(
                tree,
                () => app.CurrentSession.ActiveTextureKey == "blue.png",
                "The initial blue texture did not load."
            );

            MainViewportArea area = app.GetNode<MainViewportArea>("UI/MainArea/Viewport/Container");
            AppSubViewport source = area.Viewports.First();
            AppViewport pane = (AppViewport)source.GetParent();
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
            };
            void Click(float x) =>
                pane.BroadcastInput(
                    new ViewportInputEvent(
                        new Ray(new Vector3(x, 0.5f, 2), Vector3.Forward),
                        click,
                        source
                    )
                );

            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            CommandStack commands = app.CurrentSession.Commands;
            int undoCount = commands.UndoCount;
            click.CtrlPressed = true;
            Click(0.5f);
            AssertThat(commands.UndoCount).IsEqual(undoCount);
            AssertThat(app.CurrentSession.Selection.IsEmpty).IsTrue();

            click.CtrlPressed = false;
            Click(0.5f);
            click.ShiftPressed = true;
            Click(1.5f);
            Click(4.5f);
            click.ShiftPressed = false;
            SelectionState selection = app.CurrentSession.Selection;
            AssertThat(selection.Count).IsEqual(3);
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(0u);
            AssertThat(mesh.GetFaceMaterialId(second)).IsEqual(0u);
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(0u);
            SelectionState.Snapshot before = selection.Capture();
            Node3D world = app.GetNode<Node3D>("%World");
            MeshInstance3D highlight = world.GetNode<MeshInstance3D>(
                $"FaceHighlights/FaceHighlight_{meshId:N}"
            );
            MeshInstance3D rendered = world.GetNode<MeshInstance3D>($"Mesh_{otherId:N}");
            undoCount = commands.UndoCount;

            click.CtrlPressed = true;
            Click(5.5f);
            uint blue = mesh.GetFaceMaterialId(second);
            AssertThat(document.Materials.GetKey(blue)).IsEqual("blue.png");
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(blue);
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(blue);
            AssertThat(other.GetFaceMaterialId(second)).IsEqual(0u);
            AssertThat(rendered.Mesh.GetSurfaceCount()).IsEqual(2);
            Click(3f);
            AssertThat(commands.UndoCount).IsEqual(undoCount + 1);
            AssertThat(changes)
                .ContainsExactly(
                    new DocumentMeshChange(meshId, DocumentMeshChangeKind.Surface),
                    new DocumentMeshChange(otherId, DocumentMeshChangeKind.Surface)
                );

            Press(rows, BrowsePath);
            TextureBrowserWindow browser = app.GetNode<TextureBrowserWindow>(
                "TextureBrowserWindow"
            );
            ItemList list = browser.GetNode<ItemList>("%Textures");
            Select(list, 1);
            Button choose = browser.GetNode<Button>("%Choose");
            await WaitUntil(tree, () => !choose.Disabled, "The red texture did not load.");
            Press(browser, "%Choose");
            AssertThat(app.CurrentSession.ActiveTextureKey).IsEqual("red.png");
            AssertThat(commands.UndoCount).IsEqual(undoCount + 1);

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(0u);
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(0u);
            AssertThat(mesh.GetFaceMaterialId(second)).IsEqual(0u);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(blue);
            AssertThat(mesh.GetFaceMaterialId(second)).IsEqual(blue);
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(blue);

            Click(3f);
            uint red = mesh.GetFaceMaterialId(second);
            AssertThat(document.Materials.GetKey(red)).IsEqual("red.png");
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(red);
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(red);
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(mesh.GetFaceMaterialId(first)).IsEqual(blue);
            AssertThat(mesh.GetFaceMaterialId(second)).IsEqual(blue);
            AssertThat(other.GetFaceMaterialId(first)).IsEqual(blue);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.GetFaceMaterialId(second)).IsEqual(red);
            AssertThat(mesh.Triangulate(second).UVs).ContainsExactly(originalUVs);
            AssertThat(before.Matches(selection)).IsTrue();
            AssertThat(
                    world.GetNode<MeshInstance3D>($"FaceHighlights/FaceHighlight_{meshId:N}")
                        == highlight
                )
                .IsTrue();

            string path = Path.Combine(temp.FullName, "painted.treditor");
            app.SaveDocument(path);
            Document reopened = Document.Deserialize(path);
            using HalfEdgeMesh savedMesh = reopened.GetMesh(meshId);
            using HalfEdgeMesh savedOther = reopened.GetMesh(otherId);
            AssertThat(reopened.Materials.GetKey(savedMesh.GetFaceMaterialId(first)))
                .IsEqual("red.png");
            AssertThat(reopened.Materials.GetKey(savedMesh.GetFaceMaterialId(second)))
                .IsEqual("red.png");
            AssertThat(reopened.Materials.GetKey(savedOther.GetFaceMaterialId(first)))
                .IsEqual("red.png");
            AssertThat(savedOther.GetFaceMaterialId(second)).IsEqual(0u);
            AssertThat(savedMesh.Triangulate(second).UVs).ContainsExactly(originalUVs);
        }
        finally
        {
            app.Free();
            temp.Delete(recursive: true);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void Select(ItemList list, int index)
    {
        list.Select(index);
        list.EmitSignal(ItemList.SignalName.ItemSelected, index);
    }

    private static void Press(Node root, string path) =>
        root.GetNode<Button>(path).EmitSignal(Button.SignalName.Pressed);

    private static async Task WaitUntil(SceneTree tree, Func<bool> condition, string failure)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            SceneTreeTimer timer = tree.CreateTimer(0.02);
            await tree.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
        }
        AssertThat(condition()).OverrideFailureMessage(failure).IsTrue();
    }
}
