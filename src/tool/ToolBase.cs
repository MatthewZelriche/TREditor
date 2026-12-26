using Godot;

public abstract class ToolBase
{
    public abstract string Name { get; }
    public abstract SelectionMode SupportedModes { get; }
    protected static SelectionMode AllSelectionModes =>
        SelectionMode.Object | SelectionMode.Vertex | SelectionMode.Edge | SelectionMode.Face;

    internal void Activate(MainViewportArea mainViewportArea)
    {
        OnActivate();
        mainViewportArea.InputReceived += OnViewportInputReceived;
        mainViewportArea.CameraLookStarted += OnCameraLookStarted;
    }

    internal void Deactivate(MainViewportArea mainViewportArea)
    {
        mainViewportArea.InputReceived -= OnViewportInputReceived;
        mainViewportArea.CameraLookStarted -= OnCameraLookStarted;
        OnDeactivate();
    }

    protected virtual void OnActivate() { }

    protected virtual void OnDeactivate() { }

    protected virtual void OnCameraLookStarted() { }

    protected abstract void OnViewportInputReceived(ViewportInputEvent @event);

    // Returns true when the tool consumes a key event from App's input handler.
    internal virtual bool TryHandleAppKeyInput(InputEventKey key, Control? focus) => false;

    public virtual Control? CreateSettingsPanel()
    {
        return null;
    }

    public virtual void DetachSettingsPanel(Control settingsPanel) { }
}
