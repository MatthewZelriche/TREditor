using System;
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
    private ToolBase? _activeTool;
    private bool _disposed;

    public SelectionState Selection => _session.Selection;
    public bool HasActivePreview => ActivePreview is not null;
    private InteractivePreviewTool? ActivePreview => _activeTool as InteractivePreviewTool;

    public event Action? PreviewModeChanged;

    public ToolController(
        Session session,
        DocumentSceneSynchronizer scene,
        EditorVisualService visuals,
        MainViewportArea viewport,
        SidePanelController sidePanel
    )
    {
        _session = session;
        _viewport = viewport;
        _sidePanel = sidePanel;
        _picking = scene.Picking;
        _registry = CreateRegistry(session, scene, visuals);

        _session.Commands.Tools = this;
        Selection.Changed += RefreshToolList;
        _sidePanel.ToolSelected += OnToolSelected;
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
        ToolActivation after = (_activeTool!.SupportedModes & mode) == mode
            ? before
            : new ToolActivation(typeof(TransformTool));
        _session.Commands.Execute(
            new SelectionChangedCommand(this, mode, before, after)
        );
    }

    public bool TryHandleKeyInput(InputEventKey key, Control? focus) =>
        _activeTool?.TryHandleAppKeyInput(key, focus) == true;

    public void RefreshTransformSpace() => (_activeTool as TransformTool)?.RefreshTransformSpace();

    public void CancelTransform() => (_activeTool as TransformTool)?.CancelTransform();

    internal void WithCommittedGeometry(Action action)
    {
        if (_activeTool is BevelTool bevel)
        {
            bevel.WithCommittedGeometry(action);
        }
        else
        {
            action();
        }
    }

    internal bool TryUndoPreview() => ActivePreview?.TryUndoPreview() == true;

    internal bool TryRedoPreview() => ActivePreview?.TryRedoPreview() == true;

    internal void PrepareCommand(Command command, bool recordPreviewExit)
    {
        // Bevel still uses gesture commits until it adopts the interactive lifecycle.
        // // TODO: Gross, must be remove when we move to InteractivePreviewTool
        (_activeTool as BevelTool)?.RollbackPreview();
        if (ActivePreview is not { } preview || command.HandlesActivePreview(preview.PreviewSession))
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
        _sidePanel.ToolSelected -= OnToolSelected;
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
        ToolBase next = _registry.GetTool(activation.ToolType);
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
            _sidePanel.SetToolSettings(next.CreateSettingsPanel());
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

    private void ExitPreview() => OnToolSelected(typeof(TransformTool));

    private void OnToolSelected(Type toolType)
    {
        ToolActivation before = CaptureActivation();
        if (toolType != before.ToolType)
        {
            ToolBase nextTool = _registry.GetTool(toolType);
            _session.Commands.Execute(new ChangeToolCommand(this, before, nextTool));
        }
    }

    private void RefreshToolList() => _sidePanel.SetTools(_registry.GetToolsForMode(Selection.Mode));

    private static ToolRegistry CreateRegistry(
        Session session, DocumentSceneSynchronizer scene, EditorVisualService visuals
    )
    {
        PickingService picking = scene.Picking;
        ToolRegistry registry = new();
        registry.Register(() => new PrimitiveTool(session.Document, session.Commands, picking, visuals));
        registry.Register(() => new MergeVerticesTool(session, picking, visuals));
        registry.Register(() => new BevelTool(session, scene, visuals));
        registry.Register(() => new FlipNormalsTool(session, picking));
        registry.Register(() => new TransformTool(
            session.Document, session.Commands, session.Selection, picking, visuals
        ));
        return registry;
    }
}
