using Godot;

public abstract class ToolBase
{
    public abstract string Name { get; }
    public abstract SelectionMode SupportedModes { get; }
    protected static SelectionMode AllSelectionModes =>
        SelectionMode.Object | SelectionMode.Vertex | SelectionMode.Edge | SelectionMode.Face;
    private protected ToolServices _services = null!;

    internal void Activate(MainViewportArea mainViewportArea, ToolServices services)
    {
        _services = services;
        OnActivate();
        mainViewportArea.InputReceived += OnInputReceived;
    }

    internal void Deactivate(MainViewportArea mainViewportArea)
    {
        mainViewportArea.InputReceived -= OnInputReceived;
        OnDeactivate();
    }

    protected virtual void OnActivate() { }

    protected virtual void OnDeactivate() { }

    protected abstract void OnInputReceived(ViewportInputEvent @event);

    public virtual Control? CreateSettingsPanel()
    {
        return null;
    }

    public virtual void DetachSettingsPanel(Control settingsPanel) { }
}
