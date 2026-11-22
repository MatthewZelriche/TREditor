using System.Globalization;
using Godot;

public partial class SnapSettingsController : HBoxContainer
{
    private const int OffItemId = 0;

    private MenuButton _gridSnap = null!;
    private MenuButton _angleSnap = null!;

    public override void _Ready()
    {
        _gridSnap = GetNode<MenuButton>("GridSnap");
        _angleSnap = GetNode<MenuButton>("AngleSnap");

        PopulateMenu(_gridSnap.GetPopup(), GlobalSettings.GridSnapPresets, degrees: false);
        PopulateMenu(_angleSnap.GetPopup(), GlobalSettings.AngleSnapPresets, degrees: true);
        _gridSnap.GetPopup().IdPressed += OnGridSnapSelected;
        _angleSnap.GetPopup().IdPressed += OnAngleSnapSelected;
        GlobalSettings.Changed += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        GlobalSettings.Changed -= Refresh;
    }

    private static void PopulateMenu(
        PopupMenu menu,
        System.Collections.Generic.IReadOnlyList<float> presets,
        bool degrees
    )
    {
        menu.Clear();
        menu.AddRadioCheckItem("Off", OffItemId);
        menu.AddSeparator();
        for (int index = 0; index < presets.Count; index++)
        {
            string suffix = degrees ? "°" : string.Empty;
            menu.AddRadioCheckItem($"{FormatValue(presets[index])}{suffix}", index + 1);
        }
    }

    private void OnGridSnapSelected(long id)
    {
        GlobalSettings.GridSnapSize = GetSelectedValue(id, GlobalSettings.GridSnapPresets);
    }

    private void OnAngleSnapSelected(long id)
    {
        GlobalSettings.AngleSnapDegrees = GetSelectedValue(
            id,
            GlobalSettings.AngleSnapPresets
        );
    }

    private void Refresh()
    {
        RefreshMenu(
            _gridSnap,
            "Grid",
            GlobalSettings.GridSnapSize,
            GlobalSettings.GridSnapPresets,
            degrees: false
        );
        RefreshMenu(
            _angleSnap,
            "Angle",
            GlobalSettings.AngleSnapDegrees,
            GlobalSettings.AngleSnapPresets,
            degrees: true
        );
    }

    private static void RefreshMenu(
        MenuButton button,
        string label,
        float? selected,
        System.Collections.Generic.IReadOnlyList<float> presets,
        bool degrees
    )
    {
        string suffix = degrees && selected.HasValue ? "°" : string.Empty;
        button.Text = selected is { } value
            ? $"{label}: {FormatValue(value)}{suffix}"
            : $"{label}: Off";

        PopupMenu menu = button.GetPopup();
        menu.SetItemChecked(menu.GetItemIndex(OffItemId), !selected.HasValue);
        for (int index = 0; index < presets.Count; index++)
        {
            int id = index + 1;
            menu.SetItemChecked(
                menu.GetItemIndex(id),
                selected.HasValue && selected.Value == presets[index]
            );
        }
    }

    private static float? GetSelectedValue(
        long id,
        System.Collections.Generic.IReadOnlyList<float> presets
    )
    {
        return id == OffItemId ? null : presets[(int)id - 1];
    }

    private static string FormatValue(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
