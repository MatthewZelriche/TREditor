using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using Godot;

internal enum TextureCatalogStatus
{
    Unset,
    Missing,
    Unreadable,
    Partial,
    Ready,
}

internal sealed record TextureCatalogEntry(string Key, string Filename, string BaseColorPath);

internal sealed class TextureCatalog
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
    };

    public IReadOnlyDictionary<string, TextureCatalogEntry> Entries { get; private set; } =
        ReadOnlyDictionary<string, TextureCatalogEntry>.Empty;
    public TextureCatalogStatus Status { get; private set; }
    public event Action? Rescanned;

    public bool TryLoadBaseColor(string key, Image image)
    {
        if (
            !Entries.TryGetValue(key, out TextureCatalogEntry? entry)
            || image.Load(entry.BaseColorPath) != Error.Ok
            || image.IsEmpty()
        )
        {
            return false;
        }

        image.GenerateMipmaps();
        return true;
    }

    public void Rescan(string root)
    {
        SortedDictionary<string, TextureCatalogEntry> entries = new(StringComparer.Ordinal);
        Status = root.Length == 0 ? TextureCatalogStatus.Unset : Scan(root, entries);
        Entries = new ReadOnlyDictionary<string, TextureCatalogEntry>(entries);
        Rescanned?.Invoke();
    }

    private static TextureCatalogStatus Scan(
        string root,
        SortedDictionary<string, TextureCatalogEntry> entries
    )
    {
        EnumerationOptions options = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
        Stack<DirectoryInfo> directories = new();
        DirectoryInfo rootDirectory = new(root);
        directories.Push(rootDirectory);
        TextureCatalogStatus status = TextureCatalogStatus.Ready;

        while (directories.TryPop(out DirectoryInfo? directory))
        {
            try
            {
                foreach (FileSystemInfo item in directory.EnumerateFileSystemInfos("*", options))
                {
                    if (item is DirectoryInfo child)
                    {
                        // Directory links can point outside the catalog or back to an ancestor.
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            directories.Push(child);
                        }
                    }
                    else if (ImageExtensions.Contains(item.Extension))
                    {
                        string key = Path.GetRelativePath(root, item.FullName)
                            .Replace(Path.DirectorySeparatorChar, '/');
                        entries.Add(key, new TextureCatalogEntry(key, item.Name, item.FullName));
                    }
                }
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                if (directory == rootDirectory && entries.Count == 0 && directories.Count == 0)
                {
                    return exception is DirectoryNotFoundException
                        ? TextureCatalogStatus.Missing
                        : TextureCatalogStatus.Unreadable;
                }
                status = TextureCatalogStatus.Partial;
            }
        }

        return status;
    }
}
