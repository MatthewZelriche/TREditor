using System.Diagnostics;
using Godot;
using TREditor.Mesh;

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
        if (
            @event.InputEvent
                is not InputEventMouseButton
                {
                    ButtonIndex: MouseButton.Left,
                    Pressed: true,
                }
            || @event.Ray is not { } ray
        )
        {
            return;
        }

        if (_services.pickingService.PickObject(ray) is not { } hit)
        {
            return;
        }

        HalfEdgeMesh mesh = _options.Primitive switch
        {
            PrimitiveToolSettings.PrimitiveKind.Box => PrimitiveMeshFactory.CreateBox(
                _options.Box
            ),
            PrimitiveToolSettings.PrimitiveKind.Cylinder => PrimitiveMeshFactory.CreateCylinder(
                _options.Cylinder
            ),
            _ => throw new UnreachableException(),
        };
        Transform3D transform = new(Basis.Identity, hit.Position);
        _services.commandStack.Execute(new AddMeshCommand(mesh, transform));
    }

    private void OnSettingsChanged(PrimitiveToolOptions options)
    {
        _options = options;
    }
}
