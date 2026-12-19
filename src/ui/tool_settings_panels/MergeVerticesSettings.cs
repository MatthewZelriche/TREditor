using System;
using Godot;

public partial class MergeVerticesSettings : VBoxContainer
{
    private OptionButton _position = null!;
    private Button _merge = null!;
    private Label _unavailable = null!;
    private Label _warning = null!;
    private Timer _warningTimer = null!;

    internal event Action<VertexMergePosition>? PositionSelected;
    internal event Action? MergeRequested;

    public override void _Ready()
    {
        _position = GetNode<OptionButton>("Position");
        _merge = GetNode<Button>("Actions/Merge");
        _unavailable = GetNode<Label>("Actions/Unavailable");
        _warning = GetNode<Label>("Warning");
        _warningTimer = GetNode<Timer>("WarningTimer");

        foreach (VertexMergePosition position in Enum.GetValues<VertexMergePosition>())
        {
            _position.AddItem(position.ToString(), (int)position);
        }
        _position.ItemSelected += index =>
        {
            PositionSelected?.Invoke((VertexMergePosition)_position.GetItemId((int)index));
            _position.ReleaseFocus();
        };
        _merge.Pressed += () => MergeRequested?.Invoke();
        _warningTimer.Timeout += ClearWarning;
    }

    internal void SelectPosition(VertexMergePosition position) =>
        _position.Select(_position.GetItemIndex((int)position));

    internal void SetUnavailableReason(string? reason)
    {
        _merge.Disabled = reason is not null;
        _merge.TooltipText = reason ?? "";
        _unavailable.Visible = reason is not null;
        _unavailable.TooltipText = _merge.TooltipText;
        ClearWarning();
    }

    internal void ShowWarning(string message)
    {
        _warning.Text = $"⚠ {message}";
        _warning.Show();
        _warningTimer.Start();
    }

    private void ClearWarning()
    {
        _warning.Hide();
        _warningTimer.Stop();
    }
}
