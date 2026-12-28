using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

internal sealed class TextureThumbnailCache(TextureCatalog catalog, int size)
{
    private IReadOnlyDictionary<string, TextureCatalogEntry>? _entries;
    private readonly Dictionary<string, Task<Texture2D?>> _thumbnails = new(StringComparer.Ordinal);

    public bool IsReady(string key) =>
        ReferenceEquals(_entries, catalog.Entries)
        && _thumbnails.TryGetValue(key, out Task<Texture2D?>? task)
        && task.IsCompletedSuccessfully
        && task.Result is not null;

    public Task<Texture2D?> GetAsync(string key)
    {
        IReadOnlyDictionary<string, TextureCatalogEntry> entries = catalog.Entries;
        if (!ReferenceEquals(_entries, entries))
        {
            _entries = entries;
            _thumbnails.Clear();
        }

        if (!entries.TryGetValue(key, out TextureCatalogEntry? entry))
        {
            return Task.FromResult<Texture2D?>(null);
        }
        if (!_thumbnails.TryGetValue(key, out Task<Texture2D?>? task))
        {
            task = LoadAsync(entry.BaseColorPath, entries);
            _thumbnails.Add(key, task);
        }
        return task;
    }

    private async Task<Texture2D?> LoadAsync(
        string path,
        IReadOnlyDictionary<string, TextureCatalogEntry> entries
    )
    {
        // Decode and resize independent image data off the UI thread. Upload on the UI thread.
        using Image? image = await Task.Run(() => Decode(path));
        return image is not null && ReferenceEquals(entries, catalog.Entries)
            ? ImageTexture.CreateFromImage(image)
            : null;
    }

    private Image? Decode(string path)
    {
        using Image source = new();
        if (source.Load(path) != Error.Ok || source.IsEmpty())
        {
            return null;
        }

        Vector2I original = source.GetSize();
        float scale = (float)size / Math.Max(original.X, original.Y);
        int width = Math.Max(1, Mathf.RoundToInt(original.X * scale));
        int height = Math.Max(1, Mathf.RoundToInt(original.Y * scale));
        source.Convert(Image.Format.Rgba8);
        source.Resize(
            width,
            height,
            scale > 1f ? Image.Interpolation.Nearest : Image.Interpolation.Lanczos
        );

        Image thumbnail = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        thumbnail.BlitRect(
            source,
            new Rect2I(0, 0, width, height),
            new Vector2I((size - width) / 2, (size - height) / 2)
        );
        return thumbnail;
    }
}
