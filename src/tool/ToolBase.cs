using Godot;

public abstract class ToolBase
{
    public abstract string Name { get; }

    public virtual void Activate() { }

    public virtual void Deactivate() { }

    public virtual Control? CreateSettingsPanel()
    {
        return null;
    }
}
