using System;
using Godot;

public partial class TextureBrowserWindow : Window
{
    private enum ThumbnailStatus
    {
        Pending,
        Ready,
        Unreadable,
    }

    private const string UnreadableImage =
        "This image could not be read. Choose another image or repair the file and reopen the browser.";

    private ItemList _list = null!;
    private Label _status = null!;
    private Button _choose = null!;
    private Button _preferences = null!;
    private Texture2D _placeholder = null!;
    private Texture2D _unreadable = null!;
    private Action _refreshCatalog = null!;
    private Action _openPreferences = null!;
    private TextureCatalogEntry[] _entries = [];
    private ThumbnailStatus[] _thumbnailStatus = [];
    private bool _loading;
    private bool _showSelection;
    private bool _layoutDirty;
    private bool _visibleRangeDirty;
    private int _firstVisible;
    private int _visibleEnd;

    internal TextureCatalog Catalog { get; private set; } = null!;
    internal TextureThumbnailCache Thumbnails { get; private set; } = null!;
    internal event Action<string>? Chosen;

    public override void _Ready()
    {
        _list = GetNode<ItemList>("%Textures");
        _status = GetNode<Label>("%Status");
        _choose = GetNode<Button>("%Choose");
        _preferences = GetNode<Button>("%OpenPreferences");
        _placeholder = CreatePlaceholder(unreadable: false);
        _unreadable = CreatePlaceholder(unreadable: true);

        CloseRequested += Hide;
        WindowInput += OnWindowInput;
        GetNode<Button>("%Cancel").Pressed += Hide;
        _preferences.Pressed += () =>
        {
            Hide();
            _openPreferences();
        };
        _choose.Pressed += () => Confirm(SelectedIndex);
        _list.ItemSelected += _ => UpdateStatus();
        _list.ItemActivated += index => Confirm((int)index);
        _list.Resized += () => _layoutDirty = true;
        _list.GetVScrollBar().ValueChanged += _ => _visibleRangeDirty = true;
    }

    internal void Initialize(TextureCatalog catalog, Action refreshCatalog, Action openPreferences)
    {
        Catalog = catalog;
        Thumbnails = new TextureThumbnailCache(catalog, _list.FixedIconSize.X);
        _refreshCatalog = refreshCatalog;
        _openPreferences = openPreferences;
        Catalog.Rescanned += OnCatalogRescanned;
    }

    public override void _ExitTree()
    {
        if (Catalog is not null)
        {
            Catalog.Rescanned -= OnCatalogRescanned;
        }
    }

    internal void Open(Func<string?> getCurrentKey)
    {
        if (Visible)
        {
            GrabFocus();
            return;
        }

        _refreshCatalog();
        Populate(getCurrentKey());
        PopupCentered(Size);
        (_entries.Length == 0 ? (Control)_preferences : _list).GrabFocus();
    }

    internal void HighlightInitialTexture(string key)
    {
        if (!Visible || SelectedIndex >= 0)
        {
            return;
        }

        int index = Array.FindIndex(_entries, entry => entry.Key == key);
        if (index >= 0)
        {
            _list.Select(index);
            _list.EnsureCurrentIsVisible();
            UpdateStatus();
        }
    }

    private void OnWindowInput(InputEvent input)
    {
        if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            SetInputAsHandled();
            Hide();
        }
    }

    private int SelectedIndex => _list.GetSelectedItems() is [int index] ? index : -1;

    private void OnCatalogRescanned()
    {
        if (Visible)
        {
            int index = SelectedIndex;
            Populate(index >= 0 ? _entries[index].Key : null);
        }
    }

    private void Populate(string? selectedKey)
    {
        _entries = [.. Catalog.Entries.Values];
        _thumbnailStatus = new ThumbnailStatus[_entries.Length];
        _list.Clear();
        foreach (TextureCatalogEntry entry in _entries)
        {
            int index = _list.AddItem(entry.Filename, _placeholder);
            _list.SetItemTooltip(index, entry.Key);
            if (entry.Key == selectedKey)
            {
                _list.Select(index);
            }
        }

        _list.GetVScrollBar().Value = 0;
        _showSelection = SelectedIndex >= 0;
        _layoutDirty = true;
        _list.Visible = _entries.Length != 0;
        UpdateStatus();
    }

    public override void _Process(double delta)
    {
        if (!Visible || _entries.Length == 0 || _loading)
        {
            return;
        }

        if (_layoutDirty)
        {
            _list.ForceUpdateListSize();
            if (_showSelection)
            {
                _list.EnsureCurrentIsVisible();
                _showSelection = false;
            }
            _layoutDirty = false;
            _visibleRangeDirty = true;
        }
        if (_visibleRangeDirty)
        {
            ScrollBar scroll = _list.GetVScrollBar();
            _firstVisible = FindFirstItemPast(scroll.Value, useBottomEdge: true);
            _visibleEnd = FindFirstItemPast(scroll.Value + _list.Size.Y, useBottomEdge: false);
            _visibleRangeDirty = false;
        }

        int selected = SelectedIndex;
        if (selected >= 0 && _thumbnailStatus[selected] == ThumbnailStatus.Pending)
        {
            LoadThumbnail(selected);
            return;
        }
        while (_firstVisible < _visibleEnd)
        {
            int index = _firstVisible++;
            if (_thumbnailStatus[index] == ThumbnailStatus.Pending)
            {
                LoadThumbnail(index);
                return;
            }
        }
    }

    private int FindFirstItemPast(double y, bool useBottomEdge)
    {
        // ItemList reports unscrolled rectangles in row order, including a partial final row.
        int first = 0;
        int end = _entries.Length;
        while (first < end)
        {
            int middle = first + (end - first) / 2;
            Rect2 rect = _list.GetItemRect(middle);
            if ((useBottomEdge ? rect.End.Y : rect.Position.Y) <= y)
            {
                first = middle + 1;
            }
            else
            {
                end = middle;
            }
        }
        return first;
    }

    private async void LoadThumbnail(int index)
    {
        _loading = true;
        TextureCatalogEntry[] entries = _entries;
        TextureCatalogEntry entry = entries[index];
        try
        {
            Texture2D? texture = await Thumbnails.GetAsync(entry.Key);
            if (!IsInstanceValid(this) || !IsInsideTree() || !ReferenceEquals(entries, _entries))
            {
                return;
            }
            _thumbnailStatus[index] = texture is null
                ? ThumbnailStatus.Unreadable
                : ThumbnailStatus.Ready;
            _list.SetItemIcon(index, texture ?? _unreadable);
            if (texture is null)
            {
                _list.SetItemTooltip(index, $"{entry.Key}\n{UnreadableImage}");
            }
            UpdateStatus();
        }
        finally
        {
            _loading = false;
        }
    }

    private async void Confirm(int index)
    {
        if (!Visible || index < 0)
        {
            return;
        }

        TextureCatalogEntry[] entries = _entries;
        string key = entries[index].Key;
        if (
            await Thumbnails.GetAsync(key) is not null
            && IsInstanceValid(this)
            && IsInsideTree()
            && Visible
            && ReferenceEquals(entries, _entries)
            && SelectedIndex == index
        )
        {
            Hide();
            Chosen?.Invoke(key);
        }
    }

    private void UpdateStatus()
    {
        int index = SelectedIndex;
        ThumbnailStatus? selected = index < 0 ? null : _thumbnailStatus[index];
        _choose.Disabled = selected != ThumbnailStatus.Ready;
        _preferences.Visible =
            _entries.Length == 0 || Catalog.Status == TextureCatalogStatus.Partial;
        _status.Text = Catalog.Status switch
        {
            TextureCatalogStatus.Unset =>
                "Set a texture folder in Preferences under Game Configuration.",
            TextureCatalogStatus.Missing =>
                "The texture folder is missing. Choose another folder in Preferences.",
            TextureCatalogStatus.Unreadable =>
                "The texture folder could not be read. Check its permissions or choose another folder.",
            _ when selected == ThumbnailStatus.Unreadable => UnreadableImage,
            _ when _entries.Length == 0 =>
                "Add PNG, JPEG, or WebP images to the texture folder, or choose another folder.",
            TextureCatalogStatus.Partial =>
                "Some subfolders could not be read. Check the texture folder’s permissions.",
            _ => string.Empty,
        };
        _status.Visible = _status.Text.Length > 0;
    }

    // TODO: Replace with actual placeholder images at some point
    private Texture2D CreatePlaceholder(bool unreadable)
    {
        Vector2I size = _list.FixedIconSize;
        using Image image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgba8);
        image.Fill(new Color(0.14f, 0.15f, 0.17f));
        if (unreadable)
        {
            Color warning = new(0.90f, 0.66f, 0.27f);
            Vector2I center = size / 2;
            image.FillRect(new Rect2I(center.X - 3, center.Y - 15, 6, 20), warning);
            image.FillRect(new Rect2I(center.X - 3, center.Y + 10, 6, 6), warning);
        }
        return ImageTexture.CreateFromImage(image);
    }
}
