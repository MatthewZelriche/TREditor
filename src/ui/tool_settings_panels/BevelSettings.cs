using System;
using System.Globalization;
using Godot;
using TREditor.Mesh;

public partial class BevelSettings : VBoxContainer
{
    private const double FreeWidthStep = 0.001;
    private const string WidthHelp =
        "Distance to each outer edge in world units. The slider range follows the selected edges.";

    internal event Action<BevelOptions>? PreviewChanged;
    internal event Action<BevelOptions>? CommitRequested;

    private OptionRow _steps = null!;
    private OptionRow _shape = null!;
    private OptionRow _width = null!;
    private Label _status = null!;
    private bool _settingOptions;

    private BevelOptions Options =>
        new((int)_steps.Value, (float)_shape.Value, (float)_width.Value);

    public override void _Ready()
    {
        _steps = AddOption(
            "Steps",
            1,
            BevelOptions.MaxSteps,
            1,
            "Number of new edges on each side."
        );
        _shape = AddOption(
            "Shape",
            0,
            1,
            0.001,
            "0 flattens the strip. 1 preserves the original crease."
        );
        _width = AddOption(
            "Width",
            BevelOptions.MinWidth,
            BevelOptions.MinWidth,
            FreeWidthStep,
            WidthHelp,
            preserveTypedValue: true
        );
        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        AddChild(_status);
        GlobalSettings.Changed += RefreshWidthSnap;
        RefreshWidthSnap();
    }

    public override void _ExitTree() => GlobalSettings.Changed -= RefreshWidthSnap;

    internal void SetOptions(BevelOptions options, float widthLimit)
    {
        _settingOptions = true;
        _steps.SetValue(options.Steps);
        _shape.SetValue(options.Shape);
        _width.Slider.MaxValue = widthLimit;
        _width.SetValue(options.Width);
        _settingOptions = false;
    }

    internal void SetStatus(bool editable, string? message)
    {
        _steps.SetEditable(editable);
        _shape.SetEditable(editable);
        _width.Number.Editable = editable;
        RefreshWidthEditability();
        _status.Text = message ?? "";
        _status.Visible = message is not null;
    }

    private OptionRow AddOption(
        string label,
        double min,
        double max,
        double step,
        string help,
        bool preserveTypedValue = false
    )
    {
        AddChild(new Label { Text = label, TooltipText = help });
        HBoxContainer container = new() { Name = label };
        AddChild(container);
        HSlider slider = new()
        {
            Name = "Slider",
            MinValue = min,
            MaxValue = max,
            Step = step,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = help,
        };
        LineEdit number = new()
        {
            Name = "Value",
            CustomMinimumSize = new Vector2(72, 0),
            TooltipText = help,
        };
        OptionRow row = new(slider, number, preserveTypedValue);
        container.AddChild(slider);
        container.AddChild(number);
        slider.ValueChanged += value =>
        {
            if (_settingOptions)
            {
                return;
            }
            if (row == _width && GlobalSettings.GridSnapSize is { } snap)
            {
                (double first, double last) = GetSnappedWidthBounds(snap);
                if (first > last)
                {
                    return;
                }
                value = Math.Clamp(Mathf.Snapped(value, snap), first, last);
            }
            row.SetValue(value);
            PreviewChanged?.Invoke(Options);
        };
        slider.DragEnded += changed =>
        {
            if (changed)
            {
                CommitRequested?.Invoke(Options);
            }
        };
        number.TextSubmitted += input => SubmitNumber(label, row, input);
        number.FocusExited += row.RestoreText;
        return row;
    }

    private void RefreshWidthSnap()
    {
        _settingOptions = true;
        _width.Slider.Step = GlobalSettings.GridSnapSize is { } snap ? snap : FreeWidthStep;
        _width.Slider.SetValueNoSignal(_width.Value);
        _settingOptions = false;
        RefreshWidthEditability();
    }

    private void RefreshWidthEditability()
    {
        bool editable = _width.Number.Editable;
        bool hasSnappedWidth = true;
        if (editable && GlobalSettings.GridSnapSize is { } snap)
        {
            (double first, double last) = GetSnappedWidthBounds(snap);
            hasSnappedWidth = first <= last;
        }
        _width.Slider.Editable = editable && hasSnappedWidth;
        _width.Slider.TooltipText = hasSnappedWidth
            ? WidthHelp
            : "The grid increment exceeds the available width. Enter a width in the number box.";
    }

    private (double First, double Last) GetSnappedWidthBounds(double snap) =>
        (
            Math.Ceiling(_width.Slider.MinValue / snap) * snap,
            Math.Floor(_width.Slider.MaxValue / snap) * snap
        );

    private void SubmitNumber(string label, OptionRow row, string input)
    {
        HSlider slider = row.Slider;
        bool isWidth = row == _width;
        if (
            !double.TryParse(
                input,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value
            )
            || !double.IsFinite(value)
            || value < slider.MinValue
            || (isWidth ? (float)value > (float)slider.MaxValue : value > slider.MaxValue)
            || (row == _steps && value != Math.Truncate(value))
        )
        {
            _status.Text = isWidth
                ? $"Enter a width from {FormatValue(slider.MinValue)} to {FormatValue(slider.MaxValue)} units."
                : $"Enter a valid {label.ToLowerInvariant()} value.";
            _status.Visible = true;
            return;
        }
        row.SetValue(value);
        row.Number.ReleaseFocus();
        _status.Visible = false;
        CommitRequested?.Invoke(Options);
    }

    private static string FormatValue(double value) =>
        ((float)value).ToString(CultureInfo.InvariantCulture);

    private sealed record OptionRow(HSlider Slider, LineEdit Number, bool PreserveTypedValue)
    {
        public double Value { get; private set; }

        public void SetValue(double value)
        {
            Slider.SetValueNoSignal(value);
            Value = PreserveTypedValue
                ? Math.Clamp(value, Slider.MinValue, Slider.MaxValue)
                : Slider.Value;
            RestoreText();
        }

        public void RestoreText() => Number.Text = FormatValue(Value);

        public void SetEditable(bool editable)
        {
            Slider.Editable = editable;
            Number.Editable = editable;
        }
    }
}
