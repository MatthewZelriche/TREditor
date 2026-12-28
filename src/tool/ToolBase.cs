using Godot;

public abstract class EditorTool
{
    public abstract string Name { get; }
    public abstract SelectionMode SupportedModes { get; }
    internal virtual KeybindAction? Shortcut => null;

    protected internal const SelectionMode AllSelectionModes =
        SelectionMode.Object | SelectionMode.Vertex | SelectionMode.Edge | SelectionMode.Face;

    internal bool Supports(SelectionMode mode) => (SupportedModes & mode) == mode;
}

public abstract class ToolBase : EditorTool
{
    internal virtual bool HasLiveEdit => false;
    internal virtual bool SettingsInline => false;

    internal void Activate(MainViewportArea mainViewportArea)
    {
        OnActivate();
        mainViewportArea.InputReceived += OnViewportInputReceived;
        mainViewportArea.CameraLookStarted += OnCameraLookStarted;
        mainViewportArea.ViewportMouseExited += OnViewportMouseExited;
    }

    internal void Deactivate(MainViewportArea mainViewportArea)
    {
        mainViewportArea.InputReceived -= OnViewportInputReceived;
        mainViewportArea.CameraLookStarted -= OnCameraLookStarted;
        mainViewportArea.ViewportMouseExited -= OnViewportMouseExited;
        OnDeactivate();
    }

    protected virtual void OnActivate() { }

    protected virtual void OnDeactivate() { }

    protected virtual void OnCameraLookStarted() { }

    protected virtual void OnViewportMouseExited() { }

    protected abstract void OnViewportInputReceived(ViewportInputEvent @event);

    // Returns true when the tool consumes a key event from App's input handler.
    internal virtual bool TryHandleAppKeyInput(InputEventKey key, Control? focus) => false;

    public virtual Control? CreateSettingsPanel()
    {
        return null;
    }

    public virtual void DetachSettingsPanel(Control settingsPanel) { }
}

internal abstract class OneShotTool(KeybindAction shortcut) : EditorTool
{
    public sealed override string Name => shortcut.DisplayName;
    public sealed override SelectionMode SupportedModes => shortcut.Modes;
    internal sealed override KeybindAction Shortcut => shortcut;

    internal virtual string? RunHint => null;

    internal virtual Control? CreateOptionsPanel(System.Action changed) => null;

    // Returns the reason when the operation cannot run on the current selection.
    internal abstract string? Execute();
}
