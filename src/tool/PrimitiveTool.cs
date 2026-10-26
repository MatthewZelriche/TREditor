using System.Diagnostics;
using Godot;

[TrTool]
class PrimitiveTool : ToolBase
{
    private const string SettingsPanelPath =
        "res://src/ui/tool_settings_panels/PrimitiveToolSettings.tscn";
    private PrimitiveToolOptions _options = PrimitiveToolOptions.Default;
    private PrimitiveToolSettings? _settingsPanel;

    public override string Name => "Create Primitive";
    public override SelectionMode SupportedModes => SelectionMode.Object;

    public override Control CreateSettingsPanel()
    {
        Debug.Assert(_settingsPanel is null);

        PackedScene scene = GD.Load<PackedScene>(SettingsPanelPath);
        PrimitiveToolSettings settingsPanel = scene.Instantiate<PrimitiveToolSettings>();
        settingsPanel.SetOptions(_options);
        settingsPanel.SettingsChanged += OnSettingsChanged;
        _settingsPanel = settingsPanel;
        return settingsPanel;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        PrimitiveToolSettings primitiveSettings = (PrimitiveToolSettings)settingsPanel;
        Debug.Assert(ReferenceEquals(_settingsPanel, primitiveSettings));

        primitiveSettings.SettingsChanged -= OnSettingsChanged;
        _settingsPanel = null;
    }

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        if (@event.Ray is not { } ray)
        {
            return;
        }

        HitResult? hit = _services.pickingService.PickObject(ray);
        GD.Print("Primitive: ", hit);
    }

    private void OnSettingsChanged(PrimitiveToolOptions options)
    {
        _options = options;
    }
}
