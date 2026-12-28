using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class SidePanelController : PanelContainer
{
    public event Action<Type>? ToolInvoked;

    private VBoxContainer _toolButtons = null!;
    private VBoxContainer _toolSettingsContent = null!;
    private ScrollContainer _toolSettingsScroll = null!;
    private Label _emptySettingsState = null!;
    private readonly Dictionary<EditorTool, Button> _toolButtonsByTool = [];
    private Keybindings _bindings = null!;

    public Control? CurrentToolSettings { get; private set; }

    public override void _Ready()
    {
        _toolButtons = GetNode<VBoxContainer>(
            "MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons"
        );
        _toolSettingsContent = GetNode<VBoxContainer>(
            "MarginContainer/MainArea/ToolSettingsScroll/ToolSettings/Content"
        );
        _toolSettingsScroll = GetNode<ScrollContainer>(
            "MarginContainer/MainArea/ToolSettingsScroll"
        );
        _emptySettingsState = GetNode<Label>(
            "MarginContainer/MainArea/ToolSettingsScroll/ToolSettings/EmptyState"
        );
    }

    public void SetTools(IEnumerable<EditorTool> tools, Keybindings bindings)
    {
        _bindings = bindings;
        _toolButtonsByTool.Clear();
        foreach (Node child in _toolButtons.GetChildren())
        {
            _toolButtons.RemoveChild(child);
            child.QueueFree();
        }

        IEnumerable<EditorTool> orderedTools = tools
            .OrderBy(tool => tool is TextureTool)
            .ThenBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(tool => tool.Name, StringComparer.Ordinal)
            .ThenBy(tool => tool.GetType().FullName, StringComparer.Ordinal);

        foreach (EditorTool tool in orderedTools)
        {
            Type toolType = tool.GetType();
            VBoxContainer row = new() { Name = toolType.Name };
            HBoxContainer actions = new() { Name = "Actions" };
            Button button = new()
            {
                Name = "Run",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            button.Pressed += () => ToolInvoked?.Invoke(toolType);
            actions.AddChild(button);

            row.AddChild(actions);
            _toolButtonsByTool.Add(tool, button);

            if (
                tool is OneShotTool oneShot
                && oneShot.CreateOptionsPanel(() => RefreshButton(tool, button)) is { } options
            )
            {
                Button toggle = new()
                {
                    Name = "Options",
                    Text = "…",
                    ToggleMode = true,
                    TooltipText = $"Show options for {tool.Name}",
                    AccessibilityName = $"Options for {tool.Name}",
                };
                options.Hide();
                toggle.Toggled += expanded =>
                {
                    options.Visible = expanded;
                    toggle.TooltipText = $"{(expanded ? "Hide" : "Show")} options for {tool.Name}";
                };
                actions.AddChild(toggle);
                row.AddChild(options);
            }
            _toolButtons.AddChild(row);
        }
        RefreshBindings();
    }

    internal void RefreshBindings()
    {
        foreach ((EditorTool tool, Button button) in _toolButtonsByTool)
        {
            RefreshButton(tool, button);
        }
    }

    private void RefreshButton(EditorTool tool, Button button)
    {
        string? shortcut =
            tool.Shortcut is { } action && _bindings.GetBinding(action.Id) is { } input
                ? Keybindings.GetDisplayText(input)
                : null;
        string title = shortcut is null ? tool.Name : $"{tool.Name} [{shortcut}]";
        button.Text = title;
        button.TooltipText = tool is OneShotTool { RunHint: { } hint } ? $"{title}\n{hint}" : title;
    }

    public void SetToolSettings(Control? settingsPanel, ToolBase? tool = null)
    {
        if (CurrentToolSettings is not null)
        {
            CurrentToolSettings.GetParent().RemoveChild(CurrentToolSettings);
            CurrentToolSettings.QueueFree();
        }

        CurrentToolSettings = settingsPanel;
        bool inline = settingsPanel is not null && tool?.SettingsInline == true;
        _toolSettingsScroll.Visible = !inline;
        _emptySettingsState.Visible = settingsPanel is null;
        if (settingsPanel is not null)
        {
            Control host = inline
                ? _toolButtons.GetNode<VBoxContainer>(tool!.GetType().Name)
                : _toolSettingsContent;
            host.AddChild(settingsPanel);
        }
    }
}
