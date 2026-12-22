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
    private AcceptDialog _errorDialog = null!;
    private OptionButton _transformSpaceSelector = null!;
    public SelectionMode CurrentSelectionMode => CurrentSession.Selection.Mode;

    // Session-related logic
    public Session CurrentSession { get; private set; } = new(new Document());
    public Document CurrentDocument => CurrentSession.Document;
    public string? CurrentDocumentPath { get; private set; }

    // Tool-handling logic
    private ToolRegistry _toolRegistry = null!;
    private ToolBase? _activeTool;

    private readonly ShortcutDispatcher _shortcuts = new();

    // Document scene synchronization and editor visuals
    private Node3D _world = null!;
    private DocumentSceneSynchronizer _documentSceneSynchronizer = null!;
    private EditorVisualService _editorVisuals = null!;

    public override void _Ready()
    {
        _fileMenuController = GetNode<FileMenuController>("UI/TitleBarArea/MenuBar/File");
        _editMenuController = GetNode<EditMenuController>("UI/TitleBarArea/MenuBar/Edit");
        _settingsMenuController = GetNode<SettingsMenuController>(
            "UI/TitleBarArea/MenuBar/Settings"
        );
        _sidePanelController = GetNode<SidePanelController>("UI/MainArea/Viewport/SidePanel");
        _keybindMenu = GetNode<KeybindMenu>("KeybindMenu");
        _errorDialog = GetNode<AcceptDialog>("ErrorDialog");
        _fileMenuController.NewRequested += NewDocument;
        _fileMenuController.OpenRequested += TryLoadDocument;
        _fileMenuController.SaveRequested += TrySaveDocument;
        _fileMenuController.QuitRequested += OnQuitRequested;
        _settingsMenuController.KeybindingsRequested += () => _keybindMenu.PopupCentered();
        _sidePanelController.ToolSelected += OnToolSelected;

        _keybindMenu.CurrentBindings.Changed += () =>
            _editMenuController.RefreshShortcuts(_keybindMenu.CurrentBindings);
        _editMenuController.RefreshShortcuts(_keybindMenu.CurrentBindings);

        // Initialize Services
        CurrentSession.Commands.Changed += UpdateEditMenu;
        _editMenuController.UndoRequested += Undo;
        _editMenuController.RedoRequested += Redo;
        _world = GetNode<Node3D>("%World");
        _editorVisuals = new EditorVisualService(_world, GetMainViewportArea());
        _documentSceneSynchronizer = new DocumentSceneSynchronizer(_world, CurrentDocument);
        _toolRegistry = CreateToolRegistry();
        CurrentSession.Selection.Changed += OnSelectionChanged;

        InitializeSelectionModeButtons();
        RegisterShortcutBehavior();
        SetActiveTool(_toolRegistry.GetTool<TransformTool>());
    }

    public override void _ExitTree()
    {
        GlobalSettings.ComponentTransformSpaceChanged -= OnComponentTransformSpaceChanged;
        _documentSceneSynchronizer?.Dispose();
        _editorVisuals?.Dispose();
    }

    private void RegisterShortcutBehavior()
    {
        _shortcuts.Register(AppActions.Undo, Undo, allowEcho: true);
        _shortcuts.Register(AppActions.Redo, Redo, allowEcho: true);
        _shortcuts.Register(
            AppActions.SelectionObject,
            () => SetSelectionMode(SelectionMode.Object)
        );
        _shortcuts.Register(
            AppActions.SelectionVertex,
            () => SetSelectionMode(SelectionMode.Vertex)
        );
        _shortcuts.Register(AppActions.SelectionEdge, () => SetSelectionMode(SelectionMode.Edge));
        _shortcuts.Register(AppActions.SelectionFace, () => SetSelectionMode(SelectionMode.Face));
    }

    // Dispatch global shortcuts before offering key input to the active tool.
    public override void _Input(InputEvent @event)
    {
        // Text fields keep their own editing shortcuts.
        Control? focus = GetViewport().GuiGetFocusOwner();
        if (focus is LineEdit or TextEdit)
        {
            return;
        }

        if (
            _shortcuts.TryDispatch(@event)
            || (@event is InputEventKey key && _activeTool?.TryHandleAppKeyInput(key, focus) == true)
        )
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private void InitializeSelectionModeButtons()
    {
        _transformSpaceSelector = GetNode<OptionButton>($"{SelectionControlsPath}/TransformSpace");
        _transformSpaceSelector.ItemSelected += index =>
            GlobalSettings.ComponentTransformSpace = (TransformSpace)_transformSpaceSelector.GetItemId(
                (int)index
            );
        GlobalSettings.ComponentTransformSpaceChanged += OnComponentTransformSpaceChanged;

        foreach (SelectionMode mode in Enum.GetValues<SelectionMode>())
        {
            Button button = GetSelectionModeButton(mode);
            button.Pressed += () => SetSelectionMode(mode);
        }
        OnSelectionChanged();
    }

    private void SetSelectionMode(SelectionMode mode)
    {
        if (mode == CurrentSelectionMode)
        {
            GetSelectionModeButton(mode).ButtonPressed = true;
            return;
        }

        CurrentSession.Commands.Execute(
            new SelectionChangedCommand(CurrentSession.Selection, mode)
        );
    }

    private void OnSelectionChanged()
    {
        GetSelectionModeButton(CurrentSelectionMode).ButtonPressed = true;
        RefreshTransformSpaceSelector();

        if (
            _activeTool is not null
            && (_activeTool.SupportedModes & CurrentSelectionMode) != CurrentSelectionMode
        )
        {
            // Default tool for all modes
            SetActiveTool(_toolRegistry.GetTool<TransformTool>());
        }

        _sidePanelController.SetTools(_toolRegistry.GetToolsForMode(CurrentSelectionMode));
    }

    private void OnComponentTransformSpaceChanged()
    {
        RefreshTransformSpaceSelector();
        if (_activeTool is TransformTool transformTool)
        {
            transformTool.RefreshTransformSpace();
        }
    }

    private void RefreshTransformSpaceSelector()
    {
        bool componentMode = CurrentSelectionMode != SelectionMode.Object;
        TransformSpace space = componentMode ? GlobalSettings.ComponentTransformSpace : TransformSpace.World;
        _transformSpaceSelector.Disabled = !componentMode;
        _transformSpaceSelector.Select(_transformSpaceSelector.GetItemIndex((int)space));
    }

    private Button GetSelectionModeButton(SelectionMode mode) =>
        GetNode<Button>($"{SelectionControlsPath}/{mode}");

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
        Type? activeToolType = _activeTool?.GetType();
        DeactivateActiveTool();
        CurrentSession.Selection.Changed -= OnSelectionChanged;
        CurrentSession.Commands.Changed -= UpdateEditMenu;
        _documentSceneSynchronizer.Dispose();
        CurrentSession = new Session(document);
        _documentSceneSynchronizer = new DocumentSceneSynchronizer(_world, document);
        _toolRegistry = CreateToolRegistry();
        CurrentSession.Selection.Changed += OnSelectionChanged;
        CurrentSession.Commands.Changed += UpdateEditMenu;
        CurrentDocumentPath = path;
        _fileMenuController.SetDocumentPath(CurrentDocumentPath);
        UpdateEditMenu();
        OnSelectionChanged();

        ToolBase next =
            activeToolType is not null
            && _toolRegistry.TryGetTool(activeToolType, out ToolBase? replacement)
            && replacement is not null
            && (replacement.SupportedModes & CurrentSelectionMode) == CurrentSelectionMode
                ? replacement
                : _toolRegistry.GetTool<TransformTool>();
        SetActiveTool(next);
    }

    // Saves the current document to path.
    public void SaveDocument(string path)
    {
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
            CurrentSession.Commands.NextUndo?.Name,
            CurrentSession.Commands.NextRedo?.Name
        );
    }

    private void Undo()
    {
        if (CurrentSession.Commands.CanUndo)
        {
            (_activeTool as TransformTool)?.CancelTransform();
            CurrentSession.Commands.Undo();
        }
    }

    private void Redo()
    {
        if (CurrentSession.Commands.CanRedo)
        {
            (_activeTool as TransformTool)?.CancelTransform();
            CurrentSession.Commands.Redo();
        }
    }

    private void OnQuitRequested()
    {
        GetTree().Quit();
    }

    private void SetActiveTool(ToolBase next)
    {
        if (ReferenceEquals(_activeTool, next))
        {
            return;
        }

        DeactivateActiveTool();

        Control? nextSettings = next.CreateSettingsPanel();
        _sidePanelController.SetToolSettings(nextSettings);
        next.Activate(GetMainViewportArea());
        _activeTool = next;
    }

    private void DeactivateActiveTool()
    {
        if (_activeTool is null)
        {
            return;
        }

        _activeTool.Deactivate(GetMainViewportArea());
        if (_sidePanelController.CurrentToolSettings is not null)
        {
            _activeTool.DetachSettingsPanel(_sidePanelController.CurrentToolSettings);
        }
        _sidePanelController.SetToolSettings(null);
        _activeTool = null;
    }

    private MainViewportArea GetMainViewportArea() =>
        GetNode<MainViewportArea>("UI/MainArea/Viewport/Container");

    private ToolRegistry CreateToolRegistry()
    {
        Session session = CurrentSession;
        Document document = session.Document;
        CommandStack commands = session.Commands;
        SelectionState selection = session.Selection;
        PickingService picking = _documentSceneSynchronizer.Picking;
        EditorVisualService editorVisuals = _editorVisuals;

        ToolRegistry registry = new();
        registry.Register(() => new PrimitiveTool(document, commands, picking, editorVisuals));
        registry.Register(() => new MergeVerticesTool(session, picking, editorVisuals));
        registry.Register(() => new BevelTool(session, _documentSceneSynchronizer, editorVisuals));
        registry.Register(() => new FlipNormalsTool(session, picking));
        registry.Register(() =>
            new TransformTool(document, commands, selection, picking, editorVisuals)
        );
        return registry;
    }

    private void OnToolSelected(Type toolType)
    {
        SetActiveTool(_toolRegistry.GetTool(toolType));
    }
}
