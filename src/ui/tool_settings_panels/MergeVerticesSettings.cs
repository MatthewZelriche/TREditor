using System;
using Godot;

public partial class MergeVerticesSettings : VBoxContainer
{
    private VertexMergePosition _initialPosition;

    internal event Action<VertexMergePosition>? PositionSelected;

    internal void SetPosition(VertexMergePosition position) => _initialPosition = position;

    public override void _Ready()
    {
        OptionButton position = GetNode<OptionButton>("Position");
        foreach (VertexMergePosition value in Enum.GetValues<VertexMergePosition>())
        {
            position.AddItem(PositionLabel(value), (int)value);
        }
        position.Select(position.GetItemIndex((int)_initialPosition));
        position.ItemSelected += index =>
            PositionSelected?.Invoke((VertexMergePosition)position.GetItemId((int)index));
    }

    internal static string PositionLabel(VertexMergePosition position) =>
        position switch
        {
            VertexMergePosition.First => "First Selected",
            VertexMergePosition.Last => "Last Selected",
            _ => "Centroid",
        };
}
