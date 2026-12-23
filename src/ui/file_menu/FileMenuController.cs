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
    }

    private string? _currentDocumentPath;
    private FileDialog _openDialog = null!;
    private FileDialog _saveDialog = null!;

    internal Func<bool>? CanSave { private get; set; }

    public event Action? NewRequested;
    public event Action<string>? OpenRequested;
    public event Action<string>? SaveRequested;
    public event Action? QuitRequested;

    public override void _Ready()
    {
        IdPressed += OnFileMenuItemPressed;
        _openDialog = GetNode<FileDialog>("OpenDocumentDialog");
        _saveDialog = GetNode<FileDialog>("SaveDocumentDialog");

        _openDialog.FileSelected += path => OpenRequested?.Invoke(path);
        _saveDialog.FileSelected += path => SaveRequested?.Invoke(path);
    }

    public void SetDocumentPath(string? path)
    {
        _currentDocumentPath = path;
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

    private void SetDialogDirectory(FileDialog dialog)
    {
        if (_currentDocumentPath is not null)
        {
            dialog.CurrentDir = Path.GetDirectoryName(_currentDocumentPath) ?? string.Empty;
        }
    }
}
