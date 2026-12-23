using System;
using Godot;

internal sealed class ToolController : IDisposable
{
    private readonly Session _session;
    private readonly MainViewportArea _viewport;
    private readonly SidePanelController _sidePanel;
    private readonly ToolRegistry _registry;
    private ToolBase? _activeTool;
    private bool _disposed;

    public SelectionState Selection => _session.Selection;
    public Type? ActiveToolType => _activeTool?.GetType();

    public ToolController(
        Session session,
        DocumentSceneSynchronizer scene,
        EditorVisualService visuals,
        MainViewportArea viewport,
        SidePanelController sidePanel,
        Type? preferredToolType = null
    )
    {
        _session = session;
        _viewport = viewport;
        _sidePanel = sidePanel;
        _registry = CreateRegistry(session, scene, visuals);

        Selection.Changed += RefreshToolList;
        _sidePanel.ToolSelected += OnToolSelected;
        RefreshToolList();

        ToolBase initialTool =
            preferredToolType is not null
            && _registry.TryGetTool(preferredToolType, out ToolBase? preferredTool)
            && preferredTool is not null
            && (preferredTool.SupportedModes & Selection.Mode) == Selection.Mode
                ? preferredTool
                : _registry.GetTool<TransformTool>();
        SetActiveTool(initialTool);
    }

    public void ChangeSelectionMode(SelectionMode mode)
    {
        ToolBase currentTool = _activeTool!;
        Type beforeToolType = currentTool.GetType();
        Type afterToolType = (currentTool.SupportedModes & mode) == mode
            ? beforeToolType
            : typeof(TransformTool);
        _session.Commands.Execute(
            new SelectionChangedCommand(this, mode, beforeToolType, afterToolType)
        );
    }

    public bool TryHandleKeyInput(InputEventKey key, Control? focus) =>
        _activeTool?.TryHandleAppKeyInput(key, focus) == true;

    public void RefreshTransformSpace() => (_activeTool as TransformTool)?.RefreshTransformSpace();

    public void CancelTransform() => (_activeTool as TransformTool)?.CancelTransform();

    public void SetActiveTool(Type toolType, SelectionState.Snapshot? selection = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SetActiveTool(_registry.GetTool(toolType), selection);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sidePanel.ToolSelected -= OnToolSelected;
        Selection.Changed -= RefreshToolList;
        DeactivateActiveTool();
    }

    private void SetActiveTool(ToolBase next, SelectionState.Snapshot? selection = null)
    {
        bool changingTool = !ReferenceEquals(_activeTool, next);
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
            _sidePanel.SetToolSettings(next.CreateSettingsPanel());
            next.Activate(_viewport);
            _activeTool = next;
        }
    }

    private void DeactivateActiveTool()
    {
        if (_activeTool is null)
        {
            return;
        }

        _activeTool.Deactivate(_viewport);
        if (_sidePanel.CurrentToolSettings is { } settings)
        {
            _activeTool.DetachSettingsPanel(settings);
        }
        _sidePanel.SetToolSettings(null);
        _activeTool = null;
    }

    private void OnToolSelected(Type toolType)
    {
        Type currentToolType = _activeTool!.GetType();
        if (toolType != currentToolType)
        {
            ToolBase nextTool = _registry.GetTool(toolType);
            _session.Commands.Execute(new ChangeToolCommand(this, currentToolType, nextTool));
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
