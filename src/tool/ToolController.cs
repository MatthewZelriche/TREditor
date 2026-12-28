using System;
using System.Linq;
using Godot;

internal readonly record struct ToolActivation(
    Type ToolType,
    InteractivePreviewSession? PreviewSession = null
);

internal sealed class ToolController : IDisposable
{
    private readonly Session _session;
    private readonly MainViewportArea _viewport;
    private readonly SidePanelController _sidePanel;
    private readonly ToolRegistry _registry;
    private readonly PickingService _picking;
    private readonly Keybindings _bindings;
    private EditorTool[] _modeTools = [];
    private SelectionMode? _listedMode;
    private ToolBase? _activeTool;
    private bool _disposed;

    public SelectionState Selection => _session.Selection;
    public bool HasActivePreview => ActivePreview is not null;
    private InteractivePreviewTool? ActivePreview => _activeTool as InteractivePreviewTool;
    internal InteractivePreviewSession? ActivePreviewSession => ActivePreview?.PreviewSession;
    internal string? NextPreviewUndoName => ActivePreview?.NextUndoName;
    internal string? NextPreviewRedoName => ActivePreview?.NextRedoName;

    public event Action? PreviewModeChanged;

    public ToolController(
        Session session,
        DocumentSceneSynchronizer scene,
        EditorVisualService visuals,
        MainViewportArea viewport,
        SidePanelController sidePanel,
        Keybindings bindings,
        ToolPreferences preferences,
        TextureBrowserWindow textureBrowser
    )
    {
        _session = session;
        _viewport = viewport;
        _sidePanel = sidePanel;
        _picking = scene.Picking;
        _bindings = bindings;
        _registry = CreateRegistry(session, scene, visuals, preferences, textureBrowser);

        _session.Commands.Tools = this;
        Selection.Changed += RefreshToolList;
        _sidePanel.ToolInvoked += OnToolInvoked;
        _bindings.Changed += _sidePanel.RefreshBindings;
        _viewport.ToolMouseShortcut = TryDispatchToolShortcut;
        RefreshToolList();

        SetActiveTool(new ToolActivation(typeof(TransformTool)));
    }

    public void ChangeSelectionMode(SelectionMode mode)
    {
        if (HasActivePreview || Selection.Mode == mode)
        {
            return;
        }

        ToolActivation before = CaptureActivation();
        ToolActivation after =
            (_activeTool!.SupportedModes & mode) == mode
                ? before
                : new ToolActivation(typeof(TransformTool));
        _session.Commands.Execute(new SelectionChangedCommand(this, mode, before, after));
    }

    public bool TryHandleKeyInput(InputEventKey key, Control? focus) =>
        _activeTool?.TryHandleAppKeyInput(key, focus) == true;

    internal bool TryDispatchToolShortcut(InputEvent input)
    {
        foreach (EditorTool tool in _modeTools)
        {
            if (tool.Shortcut is { } action && input.IsActionPressed(action.Id, exactMatch: true))
            {
                InvokeTool(tool);
                return true;
            }
        }
        return false;
    }

    public void RefreshTransformSpace() => (_activeTool as TransformTool)?.RefreshTransformSpace();

    public void CancelTransform() => (_activeTool as TransformTool)?.CancelTransform();

    internal bool TryUndoPreview() => ActivePreview?.TryUndoPreview() == true;

    internal bool TryRedoPreview() => ActivePreview?.TryRedoPreview() == true;

    internal void PrepareCommand(Command command, bool recordPreviewExit)
    {
        if (
            ActivePreview is not { } preview
            || command.HandlesActivePreview(preview.PreviewSession)
        )
        {
            return;
        }

        if (recordPreviewExit)
        {
            ExitPreview();
        }
        else
        {
            SetActiveTool(new ToolActivation(typeof(TransformTool)));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Commands.Tools = null;
        _sidePanel.ToolInvoked -= OnToolInvoked;
        _bindings.Changed -= _sidePanel.RefreshBindings;
        _viewport.ToolMouseShortcut = null;
        Selection.Changed -= RefreshToolList;
        PreviewModeChanged = null;
        DeactivateActiveTool();
    }

    internal ToolActivation SetActiveTool(
        ToolActivation activation,
        SelectionState.Snapshot? selection = null
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ToolBase next = (ToolBase)_registry.GetTool(activation.ToolType);
        bool hadPreview = HasActivePreview;
        bool changingTool =
            !ReferenceEquals(_activeTool, next)
            || !ReferenceEquals(ActivePreview?.PreviewSession, activation.PreviewSession);
        if (changingTool)
        {
            DeactivateActiveTool();
        }

        if (selection is not null)
        {
            Selection.Apply(selection);
        }

        if (changingTool)
        {
            _activeTool = next;
            if (next is InteractivePreviewTool preview)
            {
                _picking.ComponentPickingEnabled = false;
                preview.OpenSession(activation.PreviewSession);
                preview.CancelRequested += ExitPreview;
            }
            _sidePanel.SetToolSettings(next.CreateSettingsPanel(), next);
            next.Activate(_viewport);
        }

        if (hadPreview != HasActivePreview)
        {
            PreviewModeChanged?.Invoke();
        }

        return CaptureActivation();
    }

    private void DeactivateActiveTool()
    {
        if (_activeTool is null)
        {
            return;
        }

        InteractivePreviewTool? preview = ActivePreview;
        _activeTool.Deactivate(_viewport);
        if (_sidePanel.CurrentToolSettings is { } settings)
        {
            _activeTool.DetachSettingsPanel(settings);
        }
        _sidePanel.SetToolSettings(null);
        if (preview is not null)
        {
            preview.CancelRequested -= ExitPreview;
            preview.CloseSession();
            _picking.ComponentPickingEnabled = true;
        }
        _activeTool = null;
    }

    private ToolActivation CaptureActivation() =>
        new(_activeTool!.GetType(), ActivePreview?.PreviewSession);

    private void ExitPreview() => OnToolInvoked(typeof(TransformTool));

    private void OnToolInvoked(Type toolType) => InvokeTool(_registry.GetTool(toolType));

    private void InvokeTool(EditorTool tool)
    {
        if (!tool.Supports(Selection.Mode))
        {
            return;
        }

        if (tool is OneShotTool oneShot)
        {
            string? failure = _activeTool!.HasLiveEdit
                ? "Finish or cancel the current edit first."
                : oneShot.Execute();
            if (failure is not null)
            {
                _viewport.ShowToolFailure(failure);
            }
            else
            {
                _viewport.ClearToolFailure();
            }
        }
        else if (!ReferenceEquals(_activeTool, tool))
        {
            _session.Commands.Execute(
                new ChangeToolCommand(this, CaptureActivation(), (ToolBase)tool)
            );
        }
    }

    private void RefreshToolList()
    {
        if (_listedMode == Selection.Mode)
        {
            return;
        }
        _listedMode = Selection.Mode;
        _modeTools = _registry.GetToolsForMode(Selection.Mode).ToArray();
        _sidePanel.SetTools(_modeTools, _bindings);
    }

    private ToolRegistry CreateRegistry(
        Session session,
        DocumentSceneSynchronizer scene,
        EditorVisualService visuals,
        ToolPreferences preferences,
        TextureBrowserWindow textureBrowser
    )
    {
        PickingService picking = scene.Picking;
        ToolRegistry registry = new();
        registry.Register(() => new PrimitiveTool(session, picking, visuals, this));
        registry.Register(() => new MergeVerticesTool(session, preferences));
        registry.Register(() => new DissolveVerticesTool(session));
        registry.Register(() => new BevelTool(session, scene, visuals, this));
        registry.Register(() => new FillFaceTool(session));
        registry.Register(() => new BridgeEdgesTool(session));
        registry.Register(() => new FlipNormalsTool(session));
        registry.Register(() => new TextureTool(session, picking, visuals, textureBrowser));
        registry.Register(() =>
            new TransformTool(session.Document, session.Commands, session.Selection, scene, visuals)
        );
        return registry;
    }
}
