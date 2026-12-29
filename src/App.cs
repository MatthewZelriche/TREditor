using System;
using System.IO;
using Godot;

public partial class App : Node
{
    private const string SelectionControlsPath =
        "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer";

    // UI-related logic
    private FileMenuController _fileMenuController = null!;
    private EditMenuController _editMenuController = null!;
    private SettingsMenuController _settingsMenuController = null!;
    private SidePanelController _sidePanelController = null!;
    private KeybindMenu _keybindMenu = null!;
    private PreferencesWindow _preferencesWindow = null!;
    private TextureBrowserWindow _textureBrowser = null!;
    private AcceptDialog _errorDialog = null!;
    private OptionButton _transformSpaceSelector = null!;
    public SelectionMode CurrentSelectionMode => CurrentSession.Selection.Mode;

    // Session-related logic
    public Session CurrentSession { get; private set; } = new(new Document());
    public Document CurrentDocument => CurrentSession.Document;
    public string? CurrentDocumentPath { get; private set; }
    private ToolController _tools = null!;

    private readonly ShortcutDispatcher _shortcuts = new();

    // Document scene synchronization and editor visuals
    private Node3D _world = null!;
    private DocumentSceneSynchronizer _documentSceneSynchronizer = null!;
    private EditorVisualService _editorVisuals = null!;
    private MainViewportArea _viewport = null!;
    internal ToolPreferences ToolPreferences { get; set; } = null!;
    internal GameConfigurationPreferences GameConfigurationPreferences { get; set; } = null!;
    internal TextureCatalog TextureCatalog { get; } = new();
    private string _scannedTextureDirectory = string.Empty;

    public override void _Ready()
    {
        _fileMenuController = GetNode<FileMenuController>("UI/TitleBarArea/MenuBar/File");
        _editMenuController = GetNode<EditMenuController>("UI/TitleBarArea/MenuBar/Edit");
        _settingsMenuController = GetNode<SettingsMenuController>(
            "UI/TitleBarArea/MenuBar/Settings"
        );
        _sidePanelController = GetNode<SidePanelController>("UI/MainArea/Viewport/SidePanel");
        _keybindMenu = GetNode<KeybindMenu>("KeybindMenu");
        _preferencesWindow = GetNode<PreferencesWindow>("PreferencesWindow");
        _textureBrowser = GetNode<TextureBrowserWindow>("TextureBrowserWindow");
        _errorDialog = GetNode<AcceptDialog>("ErrorDialog");
        _viewport = GetNode<MainViewportArea>("UI/MainArea/Viewport/Container");
        ToolPreferences ??= new ToolPreferences("user://tool-options.cfg");
        GameConfigurationPreferences ??= new GameConfigurationPreferences("user://preferences.cfg");
        GameConfigurationPreferences.Changed += OnGameConfigurationChanged;
        _preferencesWindow.Preferences = GameConfigurationPreferences;
        _preferencesWindow.TextureCatalog = TextureCatalog;
        _textureBrowser.Initialize(TextureCatalog, RefreshTextureCatalog, _preferencesWindow.Open);
        RefreshTextureCatalog();
        _fileMenuController.NewRequested += NewDocument;
        _fileMenuController.OpenRequested += TryLoadDocument;
        _fileMenuController.CanSave = () => !_tools.HasActivePreview;
        _fileMenuController.SaveRequested += TrySaveDocument;
        _fileMenuController.ExportRequested += TryExportDocument;
        _fileMenuController.QuitRequested += OnQuitRequested;
        _settingsMenuController.KeybindingsRequested += () => _keybindMenu.PopupCentered();
        _settingsMenuController.PreferencesRequested += _preferencesWindow.Open;

        _keybindMenu.CurrentBindings.Changed += RefreshMenuShortcuts;
        RefreshMenuShortcuts();

        // Initialize Services
        CurrentSession.Commands.Changed += UpdateEditMenu;
        _editMenuController.UndoRequested += Undo;
        _editMenuController.RedoRequested += Redo;
        _world = GetNode<Node3D>("%World");
        _editorVisuals = new EditorVisualService(_world, _viewport);
        _documentSceneSynchronizer = new DocumentSceneSynchronizer(
            _world,
            CurrentDocument,
            _editorVisuals,
            TextureCatalog
        );
        CurrentSession.Selection.Changed += OnSelectionChanged;

        InitializeSelectionModeButtons();
        RegisterShortcutBehavior();
        _tools = CreateToolController();
        RefreshExportMenu();
    }

    public override void _ExitTree()
    {
        _keybindMenu.CurrentBindings.Changed -= RefreshMenuShortcuts;
        GameConfigurationPreferences.Changed -= OnGameConfigurationChanged;
        GlobalSettings.ComponentTransformSpaceChanged -= OnComponentTransformSpaceChanged;
        CurrentSession.Selection.Changed -= OnSelectionChanged;
        CurrentSession.Commands.Changed -= UpdateEditMenu;
        _tools?.Dispose();
        _documentSceneSynchronizer?.Dispose();
        _editorVisuals?.Dispose();
    }

    private void RefreshTextureCatalog()
    {
        _scannedTextureDirectory = GameConfigurationPreferences.Current.TextureDirectory;
        TextureCatalog.Rescan(_scannedTextureDirectory);
    }

    private void OnGameConfigurationChanged()
    {
        if (_scannedTextureDirectory != GameConfigurationPreferences.Current.TextureDirectory)
        {
            RefreshTextureCatalog();
        }
        RefreshExportMenu();
    }

    private void RefreshExportMenu() =>
        _fileMenuController.SetExportPlugin(
            _tools.HasActivePreview
                ? null
                : ExportPluginRegistry.Find(GameConfigurationPreferences.Current.ExportPluginId)
        );

    private void RefreshMenuShortcuts()
    {
        _fileMenuController.RefreshShortcuts(_keybindMenu.CurrentBindings);
        _editMenuController.RefreshShortcuts(_keybindMenu.CurrentBindings);
    }

    private void RegisterShortcutBehavior()
    {
        _shortcuts.Register(AppActions.Save.Id, _fileMenuController.RequestSave);
        _shortcuts.Register(AppActions.Undo.Id, Undo, allowEcho: true);
        _shortcuts.Register(AppActions.Redo.Id, Redo, allowEcho: true);
        _shortcuts.Register(AppActions.Delete.Id, DeleteSelection);
        _shortcuts.Register(
            AppActions.SelectionObject.Id,
            () => SetSelectionMode(SelectionMode.Object)
        );
        _shortcuts.Register(
            AppActions.SelectionVertex.Id,
            () => SetSelectionMode(SelectionMode.Vertex)
        );
        _shortcuts.Register(
            AppActions.SelectionEdge.Id,
            () => SetSelectionMode(SelectionMode.Edge)
        );
        _shortcuts.Register(
            AppActions.SelectionFace.Id,
            () => SetSelectionMode(SelectionMode.Face)
        );
    }

    // Dispatch global shortcuts before offering key input to the active tool.
    public override void _Input(InputEvent @event)
    {
        if (_textureBrowser.Visible)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        Control? focus = GetViewport().GuiGetFocusOwner();
        if (
            _keybindMenu.Visible
            || _errorDialog.Visible
            || focus is OptionButton option && option.GetPopup().Visible
        )
        {
            return;
        }

        // Text fields keep their own editing shortcuts.
        if (focus is LineEdit or TextEdit)
        {
            if (
                _tools.HasActivePreview
                && @event is InputEventKey focusedKey
                && _tools.TryHandleKeyInput(focusedKey, focus)
            )
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (
            _shortcuts.TryDispatch(@event)
            || (
                @event is InputEventKey key
                && !_viewport.IsCameraLooking
                && (_tools.TryHandleKeyInput(key, focus) || _tools.TryDispatchToolShortcut(key))
            )
        )
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private void InitializeSelectionModeButtons()
    {
        _transformSpaceSelector = GetNode<OptionButton>($"{SelectionControlsPath}/TransformSpace");
        _transformSpaceSelector.ItemSelected += index =>
            GlobalSettings.ComponentTransformSpace = (TransformSpace)
                _transformSpaceSelector.GetItemId((int)index);
        GlobalSettings.ComponentTransformSpaceChanged += OnComponentTransformSpaceChanged;

        foreach (SelectionMode mode in Enum.GetValues<SelectionMode>())
        {
            Button button = GetSelectionModeButton(mode);
            button.Pressed += () => SetSelectionMode(mode);
        }
        OnSelectionChanged();
    }

    internal void SetSelectionMode(SelectionMode mode)
    {
        if (_tools.HasActivePreview)
        {
            return;
        }
        if (mode == CurrentSelectionMode)
        {
            GetSelectionModeButton(mode).ButtonPressed = true;
            return;
        }

        _tools.ChangeSelectionMode(mode);
    }

    private void OnSelectionChanged()
    {
        GetSelectionModeButton(CurrentSelectionMode).ButtonPressed = true;
        RefreshTransformSpaceSelector();
    }

    private void OnComponentTransformSpaceChanged()
    {
        RefreshTransformSpaceSelector();
        _tools.RefreshTransformSpace();
    }

    private void RefreshTransformSpaceSelector()
    {
        bool componentMode = CurrentSelectionMode != SelectionMode.Object;
        TransformSpace space = componentMode
            ? GlobalSettings.ComponentTransformSpace
            : TransformSpace.World;
        _transformSpaceSelector.Disabled = !componentMode;
        _transformSpaceSelector.Select(_transformSpaceSelector.GetItemIndex((int)space));
    }

    private Button GetSelectionModeButton(SelectionMode mode) =>
        GetNode<Button>($"{SelectionControlsPath}/{mode}");

    // Prevents manipulating SelectionMode via the UI during Interactive Preview
    private void RefreshSelectionModeLock()
    {
        foreach (SelectionMode mode in Enum.GetValues<SelectionMode>())
        {
            GetSelectionModeButton(mode).Disabled = _tools.HasActivePreview;
        }
        RefreshExportMenu();
    }

    // Starts a new, empty document.
    public void NewDocument()
    {
        SetDocument(new Document(), null);
    }

    // Replaces the current document with the document loaded from path.
    public void LoadDocument(string path)
    {
        Document document = Document.Deserialize(path);
        SetDocument(document, path);
    }

    private void SetDocument(Document document, string? path)
    {
        _viewport.ClearToolFailure();
        _tools.Dispose();
        CurrentSession.Selection.Changed -= OnSelectionChanged;
        CurrentSession.Commands.Changed -= UpdateEditMenu;
        _documentSceneSynchronizer.Dispose();
        CurrentSession = new Session(document);
        _documentSceneSynchronizer = new DocumentSceneSynchronizer(
            _world,
            document,
            _editorVisuals,
            TextureCatalog
        );
        CurrentSession.Selection.Changed += OnSelectionChanged;
        CurrentSession.Commands.Changed += UpdateEditMenu;
        CurrentDocumentPath = path;
        _fileMenuController.SetDocumentPath(CurrentDocumentPath);
        UpdateEditMenu();
        OnSelectionChanged();

        _tools = CreateToolController();
        RefreshSelectionModeLock();
    }

    // Saves the current document to path.
    public void SaveDocument(string path)
    {
        if (_tools.HasActivePreview)
        {
            return;
        }

        CurrentDocument.Serialize(path);
        CurrentDocumentPath = path;
        _fileMenuController.SetDocumentPath(CurrentDocumentPath);
    }

    private void TryLoadDocument(string path)
    {
        try
        {
            LoadDocument(path);
        }
        catch (Exception exception) when (IsDocumentError(exception))
        {
            ShowError("File Error", "Could not open the document.", exception);
        }
    }

    private void TrySaveDocument(string path)
    {
        try
        {
            SaveDocument(path);
        }
        catch (Exception exception) when (IsDocumentError(exception))
        {
            ShowError("File Error", "Could not save the document.", exception);
        }
    }

    private void TryExportDocument(IExportPlugin plugin, string path)
    {
        try
        {
            string[] missingTextures = plugin.Export(CurrentDocument, TextureCatalog, path);
            if (missingTextures.Length > 0)
            {
                _errorDialog.Title = "Map Exported";
                _errorDialog.DialogText =
                    $"The following textures were unavailable and exported in gray:\n\n{string.Join('\n', missingTextures)}";
                _errorDialog.PopupCentered();
            }
        }
        catch (Exception exception)
            when (IsDocumentError(exception) || exception is UnauthorizedAccessException)
        {
            ShowError("File Error", "Could not export the map.", exception);
        }
    }

    private void ShowError(string title, string summary, Exception exception)
    {
        GD.PushError(exception.ToString());
        _errorDialog.Title = title;
        _errorDialog.DialogText = $"{summary}\n\n{exception.Message}";
        _errorDialog.PopupCentered();
    }

    private static bool IsDocumentError(Exception exception)
    {
        return exception is IOException or InvalidDataException or InvalidOperationException;
    }

    private void UpdateEditMenu()
    {
        _editMenuController.SetHistory(
            CurrentSession.Commands.NextUndoName,
            CurrentSession.Commands.NextRedoName
        );
    }

    private void Undo()
    {
        if (CurrentSession.Commands.CanUndo)
        {
            _tools.CancelTransform();
        }
        CurrentSession.Commands.Undo();
    }

    private void Redo()
    {
        if (CurrentSession.Commands.CanRedo)
        {
            _tools.CancelTransform();
        }
        CurrentSession.Commands.Redo();
    }

    private void DeleteSelection()
    {
        if (CurrentSession.Selection.IsEmpty)
        {
            return;
        }

        _tools.CancelTransform();
        CurrentSession.Commands.Execute(
            new DeleteSelectionCommand(CurrentDocument, CurrentSession.Selection)
        );
    }

    private void OnQuitRequested()
    {
        GetTree().Quit();
    }

    private ToolController CreateToolController()
    {
        ToolController tools = new(
            CurrentSession,
            _documentSceneSynchronizer,
            _editorVisuals,
            _viewport,
            _sidePanelController,
            _keybindMenu.CurrentBindings,
            ToolPreferences,
            _textureBrowser
        );
        tools.PreviewModeChanged += RefreshSelectionModeLock;
        return tools;
    }
}
