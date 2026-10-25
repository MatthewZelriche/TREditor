using Godot;

public abstract class ToolBase
{
    public abstract string Name { get; }

    internal void Activate(MainViewportArea mainViewportArea)
    {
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
}
