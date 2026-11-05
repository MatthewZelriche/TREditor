using System;
using System.IO;
using System.Reflection;
using Godot;

public partial class App : Node
{
    // UI-related logic
    private FileMenuController _fileMenuController = null!;
    private EditMenuController _editMenuController = null!;
    private SettingsMenuController _settingsMenuController = null!;
    private SidePanelController _sidePanelController = null!;
    private KeybindMenu _keybindMenu = null!;
    private AcceptDialog _errorDialog = null!;
    public SelectionMode CurrentSelectionMode => CurrentSession.Selection.Mode;

    // Session-related logic
    public Session CurrentSession { get; private set; } = new(new Document());
    public Document CurrentDocument => CurrentSession.Document;
    public string? CurrentDocumentPath { get; private set; }

    // Plugin-handling logic (TODO)
    private readonly ToolRegistry _toolRegistry = new();
    private ToolBase? _activeTool;

    private const string KeybindingsPath = "user://keybinds.cfg";
    private Keybindings _keybindings = null!;
    private readonly ShortcutDispatcher _shortcuts = new();

    // List of primary services
    private DocumentRenderer _documentRenderer = null!;
    private PickingService _pickingService = null!;
    private ToolServices _toolServices = null!;

    public override void _Ready()
    {
        _toolRegistry.RegisterFrom(Assembly.GetExecutingAssembly());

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

        InitializeKeybindings();

        // Initialize Services
        CurrentSession.Commands.Changed += UpdateEditMenu;
        _editMenuController.UndoRequested += () => CurrentSession.Commands.Undo();
        _editMenuController.RedoRequested += () => CurrentSession.Commands.Redo();
        Node3D world = GetNode<Node3D>("%World");
        _documentRenderer = new DocumentRenderer(world, CurrentDocument);
        _pickingService = new PickingService(world, CurrentDocument);
        _toolServices = new ToolServices(() => CurrentSession, _pickingService, world);
        CurrentSession.Selection.Changed += OnSelectionChanged;

        InitializeSelectionModeButtons();
        RegisterShortcutBehavior();
        SetActiveTool(_toolRegistry.GetTool<TransformTool>());
    }

    public override void _ExitTree()
    {
        _pickingService?.Dispose();
    }

    private void RegisterShortcutBehavior()
    {
        _shortcuts.Register(
            AppActions.Undo,
            () => CurrentSession.Commands.Undo(),
            allowEcho: true
        );
        _shortcuts.Register(
            AppActions.Redo,
            () => CurrentSession.Commands.Redo(),
            allowEcho: true
        );
    }

    private void InitializeKeybindings()
    {
        _keybindings = Keybindings.LoadOrCreate(AppActions.All, KeybindingsPath);
        _keybindings.Changed += () => _editMenuController.RefreshShortcuts(_keybindings);
        _keybindMenu.SetKeybindings(_keybindings);
        _editMenuController.RefreshShortcuts(_keybindings);
    }

    // For intercepting and dispatching global shortcut keys
    public override void _Input(InputEvent @event)
    {
        // Text fields keep their own editing shortcuts.
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
        {
            return;
        }

        if (_shortcuts.TryDispatch(@event))
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private void InitializeSelectionModeButtons()
    {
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

        CurrentSession.Commands.Execute(new SelectionChangedCommand(mode));
    }

    private void OnSelectionChanged()
    {
        GetSelectionModeButton(CurrentSelectionMode).ButtonPressed = true;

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

    private Button GetSelectionModeButton(SelectionMode mode)
    {
        const string buttonContainerPath =
            "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer";
        return GetNode<Button>($"{buttonContainerPath}/{mode}");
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
        CurrentSession.Selection.Changed -= OnSelectionChanged;
        CurrentSession.Commands.Changed -= UpdateEditMenu;
        CurrentSession = new Session(document);
        CurrentSession.Selection.Changed += OnSelectionChanged;
        CurrentSession.Commands.Changed += UpdateEditMenu;
        CurrentDocumentPath = path;
        _documentRenderer.SetDocument(document);
        _pickingService.SetDocument(document);
        _fileMenuController.SetDocumentPath(CurrentDocumentPath);
        UpdateEditMenu();
        OnSelectionChanged();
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

        MainViewportArea mainViewportArea = GetNode<MainViewportArea>(
            "UI/MainArea/Viewport/Container"
        );
        if (_activeTool is not null)
        {
            _activeTool.Deactivate(mainViewportArea);
            if (_sidePanelController.CurrentToolSettings is not null)
            {
                _activeTool.DetachSettingsPanel(_sidePanelController.CurrentToolSettings);
            }
        }

        _activeTool = null;

        Control? nextSettings = next.CreateSettingsPanel();
        _sidePanelController.SetToolSettings(nextSettings);
        next.Activate(mainViewportArea, _toolServices);
        _activeTool = next;
    }

    private void OnToolSelected(Type toolType)
    {
        SetActiveTool(_toolRegistry.GetTool(toolType));
    }
}
