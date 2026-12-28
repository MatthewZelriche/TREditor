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
    internal event Action<BevelOptions>? OptionsEdited;
    internal event Action? ApplyRequested;

    private OptionRow _steps = null!;
    private OptionRow _shape = null!;
    private OptionRow _width = null!;
    private Label _status = null!;
    private Button _apply = null!;
    private bool _settingOptions;
    private bool _draggingSlider;
    private bool _canApplyPreview;
    private string? _previewError;
    private string? _numberError;

    private BevelOptions Options =>
        new((int)_steps.Value, (float)_shape.Value, (float)_width.Value);

    internal bool CanApply => !_apply.Disabled;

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
        _apply = new Button
        {
            Name = "Apply",
            Text = "Apply",
            Disabled = true,
        };
        _apply.Pressed += () => ApplyRequested?.Invoke();
        AddChild(_apply);
        GlobalSettings.Changed += RefreshWidthSnap;
        RefreshWidthSnap();
    }

    public override void _ExitTree() => GlobalSettings.Changed -= RefreshWidthSnap;

    internal static float GetInitialWidth(float widthLimit, float? gridSnapSize)
    {
        double width = (BevelOptions.MinWidth + widthLimit) * 0.5;
        if (gridSnapSize is { } snap)
        {
            (double first, double last) = GetSnappedWidthBounds(widthLimit, snap);
            if (first <= last)
            {
                width = Math.Clamp(Mathf.Snapped(width, snap), first, last);
            }
        }
        return (float)width;
    }

    internal void SetOptions(BevelOptions options, float widthLimit)
    {
        _settingOptions = true;
        _steps.SetValue(options.Steps);
        _shape.SetValue(options.Shape);
        _width.Slider.MaxValue = widthLimit;
        _width.SetValue(options.Width);
        _settingOptions = false;
        _numberError = null;
        RefreshStatus();
    }

    internal void SetStatus(bool editable, bool canApply, string? message)
    {
        _steps.SetEditable(editable);
        _shape.SetEditable(editable);
        _width.Number.Editable = editable;
        RefreshWidthEditability();
        _canApplyPreview = canApply;
        _previewError = message;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        string? error = _numberError ?? _previewError;
        _status.Text = error ?? "";
        _status.Visible = error is not null;
        _apply.Disabled =
            !_canApplyPreview
            || _numberError is not null
            || _steps.HasUnsubmittedText
            || _shape.HasUnsubmittedText
            || _width.HasUnsubmittedText;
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
            KeepEditingOnTextSubmit = true,
            CustomMinimumSize = new Vector2(72, 0),
            TooltipText = help,
        };
        OptionRow row = new(slider, number, preserveTypedValue);
        container.AddChild(slider);
        container.AddChild(number);
        slider.DragStarted += () => _draggingSlider = true;
        slider.DragEnded += _ =>
        {
            _draggingSlider = false;
            // The numeric width can differ from the slider's snapped value.
            OptionsEdited?.Invoke(Options);
        };
        slider.ValueChanged += value =>
        {
            if (_settingOptions)
            {
                return;
            }
            if (row == _width && GlobalSettings.GridSnapSize is { } snap)
            {
                (double first, double last) = GetSnappedWidthBounds(slider.MaxValue, snap);
                if (first > last)
                {
                    return;
                }
                value = Math.Clamp(Mathf.Snapped(value, snap), first, last);
            }
            row.SetValue(value);
            _numberError = null;
            PreviewChanged?.Invoke(Options);
            if (!_draggingSlider)
            {
                OptionsEdited?.Invoke(Options);
            }
            RefreshStatus();
        };
        number.TextSubmitted += input => SubmitNumber(label, row, input);
        number.TextChanged += _ =>
        {
            _numberError = null;
            RefreshStatus();
        };
        number.FocusExited += () =>
        {
            row.RestoreText();
            _numberError = null;
            RefreshStatus();
        };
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
            (double first, double last) = GetSnappedWidthBounds(_width.Slider.MaxValue, snap);
            hasSnappedWidth = first <= last;
        }
        _width.Slider.Editable = editable && hasSnappedWidth;
        _width.Slider.TooltipText = hasSnappedWidth
            ? WidthHelp
            : "The grid increment exceeds the available width. Enter a width in the number box.";
    }

    private static (double First, double Last) GetSnappedWidthBounds(
        double widthLimit,
        double snap
    ) => (Math.Ceiling(BevelOptions.MinWidth / snap) * snap, Math.Floor(widthLimit / snap) * snap);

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
            _numberError = isWidth
                ? $"Enter a width from {FormatValue(slider.MinValue)} to {FormatValue(slider.MaxValue)} units."
                : $"Enter a valid {label.ToLowerInvariant()} value.";
            RefreshStatus();
            return;
        }
        row.SetValue(value);
        _numberError = null;
        row.Number.ReleaseFocus();
        PreviewChanged?.Invoke(Options);
        OptionsEdited?.Invoke(Options);
        RefreshStatus();
    }

    private static string FormatValue(double value) =>
        ((float)value).ToString(CultureInfo.InvariantCulture);

    private sealed record OptionRow(HSlider Slider, LineEdit Number, bool PreserveTypedValue)
    {
        public double Value { get; private set; }
        public bool HasUnsubmittedText => Number.Text != FormatValue(Value);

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
