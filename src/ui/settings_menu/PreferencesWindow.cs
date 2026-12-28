using System.IO;
using Godot;

public partial class PreferencesWindow : Window
{
    private LineEdit _textureDirectory = null!;
    private FileDialog _directoryPicker = null!;
    private Button _save = null!;
    private Label _status = null!;

    internal GameConfigurationPreferences Preferences { private get; set; } = null!;
    internal TextureCatalog TextureCatalog { private get; set; } = null!;

    public override void _Ready()
    {
        _textureDirectory = GetNode<LineEdit>("%TextureDirectory");
        _directoryPicker = GetNode<FileDialog>("DirectoryPicker");
        _save = GetNode<Button>("%Save");
        _status = GetNode<Label>("%Status");
        GetNode<ItemList>("%Sections").Select(0);

        CloseRequested += Hide;
        GetNode<Button>("%Browse").Pressed += Browse;
        _directoryPicker.DirSelected += SetDirectoryField;
        _textureDirectory.TextChanged += UpdateDraft;
        _textureDirectory.TextSubmitted += _ => Save();
        _save.Pressed += Save;
    }

    internal void Open()
    {
        if (Visible)
        {
            if (Mode == ModeEnum.Minimized)
            {
                Mode = ModeEnum.Windowed;
            }
            GrabFocus();
            return;
        }

        TextureCatalog.Rescan(Preferences.Current.TextureDirectory);
        SetDirectoryField(Preferences.Current.TextureDirectory);
        PopupCentered();
    }

    private void Browse()
    {
        string draft = _textureDirectory.Text;
        string saved = Preferences.Current.TextureDirectory;
        if (Path.IsPathFullyQualified(draft) && Directory.Exists(draft))
        {
            _directoryPicker.CurrentDir = draft;
        }
        else if (Directory.Exists(saved))
        {
            _directoryPicker.CurrentDir = saved;
        }
        _directoryPicker.PopupCentered();
    }

    private void SetDirectoryField(string directory)
    {
        _textureDirectory.Text = directory;
        UpdateDraft(directory);
    }

    private void UpdateDraft(string directory)
    {
        _save.Disabled = directory == Preferences.Current.TextureDirectory;
        _status.Text = _save.Disabled ? GetCatalogStatus() : string.Empty;
    }

    private string GetCatalogStatus()
    {
        int count = TextureCatalog.Entries.Count;
        string found = count == 1 ? "1 image file found." : $"{count} image files found.";
        return TextureCatalog.Status switch
        {
            TextureCatalogStatus.Unset => "No texture folder selected.",
            TextureCatalogStatus.Missing => "The saved texture folder could not be found.",
            TextureCatalogStatus.Unreadable => "The saved texture folder could not be read.",
            TextureCatalogStatus.Partial => $"{found} Some folders could not be read.",
            _ => found,
        };
    }

    private void Save()
    {
        if (_save.Disabled)
        {
            return;
        }
        if (Preferences.SaveTextureDirectory(_textureDirectory.Text) is { } error)
        {
            _status.Text = error;
            return;
        }
        SetDirectoryField(Preferences.Current.TextureDirectory);
    }
}
