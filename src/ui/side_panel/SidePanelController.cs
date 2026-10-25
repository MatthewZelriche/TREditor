using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class SidePanelController : PanelContainer
{
    public event Action<Type>? ToolSelected;

    private VBoxContainer _toolButtons = null!;
    private VBoxContainer _toolSettingsContent = null!;
    private Label _emptySettingsState = null!;

    public Control? CurrentToolSettings { get; private set; }

    public override void _Ready()
    {
        _toolButtons = GetNode<VBoxContainer>(
            "MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons"
        );
        _toolSettingsContent = GetNode<VBoxContainer>(
            "MarginContainer/MainArea/ToolSettingsScroll/ToolSettings/Content"
        );
        _emptySettingsState = GetNode<Label>(
            "MarginContainer/MainArea/ToolSettingsScroll/ToolSettings/EmptyState"
        );
    }

    public void SetTools(IEnumerable<ToolBase> tools)
    {
        foreach (Node child in _toolButtons.GetChildren())
        {
            _toolButtons.RemoveChild(child);
            child.QueueFree();
        }

        IEnumerable<ToolBase> orderedTools = tools
            .OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(tool => tool.Name, StringComparer.Ordinal)
            .ThenBy(tool => tool.GetType().FullName, StringComparer.Ordinal);

        foreach (ToolBase tool in orderedTools)
        {
            Type toolType = tool.GetType();
            Button button = new() { Text = tool.Name };
            button.Pressed += () => ToolSelected?.Invoke(toolType);
            _toolButtons.AddChild(button);
        }
    }

    public void SetToolSettings(Control? settingsPanel)
    {
        if (CurrentToolSettings is not null)
        {
            _toolSettingsContent.RemoveChild(CurrentToolSettings);
            CurrentToolSettings.QueueFree();
        }

        CurrentToolSettings = settingsPanel;
        _emptySettingsState.Visible = settingsPanel is null;
        if (settingsPanel is not null)
        {
            _toolSettingsContent.AddChild(settingsPanel);
        }
    }
}
