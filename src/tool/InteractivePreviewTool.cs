using System;
using Godot;

// Acts as an opaque handle so that Interactive Preview tools can store whatever
// session state necessary for restoring Tool sessions (like in Redo)
internal abstract class InteractivePreviewSession
{
    internal virtual int HistoryCount => 0;
    internal virtual void MoveToHistoryStart() { }
    internal virtual void DiscardRedo() { }
    internal virtual bool TrimOldestUndo() => false;
    internal virtual void ClearHistory() { }
}

internal abstract class InteractivePreviewTool(Session session, EditorVisualService visuals)
    : ToolBase
{
    private InteractivePreviewSession? _previewSession;

    internal event Action? CancelRequested;

    protected Session Session { get; } = session;
    protected internal InteractivePreviewSession PreviewSession => _previewSession!;

    internal void OpenSession(InteractivePreviewSession? previous) =>
        _previewSession = previous ?? CreatePreviewSession();

    internal void CloseSession() => _previewSession = null;

    protected abstract InteractivePreviewSession CreatePreviewSession();

    protected abstract void ApplyPreview();

    // Called after committing or replaying Apply, with the result geometry in the document.
    internal abstract SelectionState.Snapshot GetAppliedSelection(
        InteractivePreviewSession visit,
        SelectionState.Snapshot originalSelection
    );

    // Releases any live recording and restores its displayed geometry.
    protected abstract void RollbackPreview();

    protected void CancelPreview() => CancelRequested?.Invoke();

    internal virtual string? NextUndoName => null;

    internal virtual string? NextRedoName => null;

    internal virtual bool TryUndoPreview() => false;

    internal virtual bool TryRedoPreview() => false;

    protected sealed override void OnActivate()
    {
        OnPreviewActivated();
        RefreshPreviewOverlays();
    }

    protected virtual void OnPreviewActivated() { }

    protected sealed override void OnDeactivate()
    {
        RollbackPreview();
        visuals.ClearComponentHighlights();
    }

    protected void RefreshPreviewOverlays()
    {
        switch (Session.Selection.Mode)
        {
            case SelectionMode.Vertex:
                visuals.ShowMeshVertices(Session.Document);
                break;
            case SelectionMode.Edge:
                visuals.ShowMeshEdges(Session.Document);
                break;
        }
    }

    protected sealed override void OnViewportInputReceived(ViewportInputEvent @event) { }

    internal sealed override bool TryHandleAppKeyInput(InputEventKey key, Control? focus)
    {
        if (!key.Pressed || key.Echo)
        {
            return false;
        }

        if (key.Keycode == Key.Escape)
        {
            CancelPreview();
            return true;
        }

        if (key.Keycode is Key.Enter or Key.KpEnter && focus is not (LineEdit or TextEdit))
        {
            ApplyPreview();
            return true;
        }

        return false;
    }
}
