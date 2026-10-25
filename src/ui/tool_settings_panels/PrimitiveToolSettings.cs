using System;
using Godot;
using TREditor.GDExtension;

public readonly record struct PrimitiveToolOptions(
    PrimitiveToolSettings.PrimitiveKind Primitive,
    BoxDescription Box,
    CylinderDescription Cylinder
)
{
    public static PrimitiveToolOptions Default =>
        new(
            PrimitiveToolSettings.PrimitiveKind.Box,
            new BoxDescription(Vector3.One),
            new CylinderDescription(1, 2, 16)
        );
}

public partial class PrimitiveToolSettings : VBoxContainer
{
    public enum PrimitiveKind
    {
        Box,
        Cylinder,
    }

    private OptionButton _primitiveType = null!;
    private Control _boxSettings = null!;
    private SpinBox _boxSizeX = null!;
    private SpinBox _boxSizeY = null!;
    private SpinBox _boxSizeZ = null!;
    private Control _cylinderSettings = null!;
    private SpinBox _cylinderRadius = null!;
    private SpinBox _cylinderHeight = null!;
    private SpinBox _cylinderRadialSegments = null!;
    private PrimitiveToolOptions _options = PrimitiveToolOptions.Default;
    private bool _initialized;
    private bool _applyingOptions;

    public event Action<PrimitiveToolOptions>? SettingsChanged;

    public PrimitiveKind SelectedPrimitive =>
        _initialized ? (PrimitiveKind)_primitiveType.GetSelectedId() : _options.Primitive;

    public BoxDescription BoxDescription =>
        _initialized
            ? new(
                new Vector3(
                    (float)_boxSizeX.Value,
                    (float)_boxSizeY.Value,
                    (float)_boxSizeZ.Value
                )
            )
            : _options.Box;

    public CylinderDescription CylinderDescription =>
        _initialized
            ? new(
                (float)_cylinderRadius.Value,
                (float)_cylinderHeight.Value,
                (int)_cylinderRadialSegments.Value
            )
            : _options.Cylinder;

    public PrimitiveToolOptions Options =>
        new(SelectedPrimitive, BoxDescription, CylinderDescription);

    public override void _Ready()
    {
        _primitiveType = GetNode<OptionButton>("PrimitiveType");
        _boxSettings = GetNode<Control>("BoxSettings");
        _boxSizeX = GetNode<SpinBox>("BoxSettings/Parameters/SizeX");
        _boxSizeY = GetNode<SpinBox>("BoxSettings/Parameters/SizeY");
        _boxSizeZ = GetNode<SpinBox>("BoxSettings/Parameters/SizeZ");
        _cylinderSettings = GetNode<Control>("CylinderSettings");
        _cylinderRadius = GetNode<SpinBox>("CylinderSettings/Parameters/Radius");
        _cylinderHeight = GetNode<SpinBox>("CylinderSettings/Parameters/Height");
        _cylinderRadialSegments = GetNode<SpinBox>(
            "CylinderSettings/Parameters/RadialSegments"
        );

        _primitiveType.AddItem("Box", (int)PrimitiveKind.Box);
        _primitiveType.AddItem("Cylinder", (int)PrimitiveKind.Cylinder);
        _initialized = true;
        ApplyOptions();

        _primitiveType.ItemSelected += OnPrimitiveSelected;
        _boxSizeX.ValueChanged += OnParameterChanged;
        _boxSizeY.ValueChanged += OnParameterChanged;
        _boxSizeZ.ValueChanged += OnParameterChanged;
        _cylinderRadius.ValueChanged += OnParameterChanged;
        _cylinderHeight.ValueChanged += OnParameterChanged;
        _cylinderRadialSegments.ValueChanged += OnParameterChanged;
    }

    public void SetOptions(PrimitiveToolOptions options)
    {
        _options = options;
        if (_initialized)
        {
            ApplyOptions();
        }
    }

    private void OnPrimitiveSelected(long index)
    {
        ShowSettings((PrimitiveKind)_primitiveType.GetItemId((int)index));
        NotifySettingsChanged();
    }

    private void OnParameterChanged(double value)
    {
        NotifySettingsChanged();
    }

    private void ApplyOptions()
    {
        _applyingOptions = true;
        _primitiveType.Select(_primitiveType.GetItemIndex((int)_options.Primitive));
        _boxSizeX.Value = _options.Box.Size.X;
        _boxSizeY.Value = _options.Box.Size.Y;
        _boxSizeZ.Value = _options.Box.Size.Z;
        _cylinderRadius.Value = _options.Cylinder.Radius;
        _cylinderHeight.Value = _options.Cylinder.Height;
        _cylinderRadialSegments.Value = _options.Cylinder.RadialSegments;
        ShowSettings(_options.Primitive);
        _applyingOptions = false;
    }

    private void NotifySettingsChanged()
    {
        if (_applyingOptions)
        {
            return;
        }

        _options = Options;
        SettingsChanged?.Invoke(_options);
    }

    private void ShowSettings(PrimitiveKind primitive)
    {
        _boxSettings.Visible = primitive == PrimitiveKind.Box;
        _cylinderSettings.Visible = primitive == PrimitiveKind.Cylinder;
    }
}
