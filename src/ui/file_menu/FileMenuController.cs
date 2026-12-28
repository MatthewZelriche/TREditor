using System;
using System.IO;
using Godot;

// Owns the File menu and its dialogs, and reports the user's requested file operations.
public partial class FileMenuController : PopupMenu
{
    private const string DefaultDocumentName = "Untitled.treditor";

    private enum FileMenuItem
    {
        New,
        Open,
        Save,
        SaveAs,
        Quit,
        Export,
    }

    private string? _currentDocumentPath;
    private FileDialog _openDialog = null!;
    private FileDialog _saveDialog = null!;
    private FileDialog _exportDialog = null!;
    private IExportPlugin? _exportPlugin;

    internal Func<bool>? CanSave { private get; set; }

    public event Action? NewRequested;
    public event Action<string>? OpenRequested;
    public event Action<string>? SaveRequested;
    public event Action? QuitRequested;
    internal event Action<IExportPlugin, string>? ExportRequested;

    public override void _Ready()
    {
        IdPressed += OnFileMenuItemPressed;
        _openDialog = GetNode<FileDialog>("OpenDocumentDialog");
        _saveDialog = GetNode<FileDialog>("SaveDocumentDialog");
        _exportDialog = GetNode<FileDialog>("ExportDocumentDialog");

        _openDialog.FileSelected += path => OpenRequested?.Invoke(path);
        _saveDialog.FileSelected += path => SaveRequested?.Invoke(path);
        _exportDialog.FileSelected += OnExportPathSelected;
    }

    public void SetDocumentPath(string? path)
    {
        _currentDocumentPath = path;
    }

    internal void SetExportPlugin(IExportPlugin? plugin)
    {
        _exportPlugin = plugin;
        SetItemDisabled(GetItemIndex((int)FileMenuItem.Export), plugin is null);
    }

    private void OnFileMenuItemPressed(long id)
    {
        FileMenuItem item = (FileMenuItem)id;
        if (item is FileMenuItem.Save or FileMenuItem.SaveAs && CanSave?.Invoke() == false)
        {
            return;
        }

        switch (item)
        {
            case FileMenuItem.New:
                NewRequested?.Invoke();
                break;
            case FileMenuItem.Open:
                ShowOpenDialog();
                break;
            case FileMenuItem.Save:
                RequestSave();
                break;
            case FileMenuItem.SaveAs:
                ShowSaveDialog();
                break;
            case FileMenuItem.Export:
                if (_exportPlugin is { } plugin)
                {
                    ShowExportDialog(plugin);
                }
                break;
            case FileMenuItem.Quit:
                QuitRequested?.Invoke();
                break;
        }
    }

    private void ShowOpenDialog()
    {
        SetDialogDirectory(_openDialog);
        _openDialog.PopupCenteredRatio();
    }

    private void RequestSave()
    {
        if (_currentDocumentPath is null)
        {
            ShowSaveDialog();
            return;
        }

        SaveRequested?.Invoke(_currentDocumentPath);
    }

    private void ShowSaveDialog()
    {
        SetDialogDirectory(_saveDialog);
        _saveDialog.CurrentFile = _currentDocumentPath is null
            ? DefaultDocumentName
            : Path.GetFileName(_currentDocumentPath);
        _saveDialog.PopupCenteredRatio();
    }

    private void ShowExportDialog(IExportPlugin plugin)
    {
        SetDialogDirectory(_exportDialog);
        _exportDialog.Filters = [plugin.FileFilter];
        string name = Path.GetFileNameWithoutExtension(_currentDocumentPath) ?? "Untitled";
        _exportDialog.CurrentFile = name + plugin.Extension;
        _exportDialog.PopupCenteredRatio();
    }

    private void OnExportPathSelected(string path)
    {
        if (_exportPlugin is { } plugin)
        {
            ExportRequested?.Invoke(plugin, path);
        }
    }

    private void SetDialogDirectory(FileDialog dialog)
    {
        if (_currentDocumentPath is not null)
        {
            dialog.CurrentDir = Path.GetDirectoryName(_currentDocumentPath) ?? string.Empty;
        }
    }
}
