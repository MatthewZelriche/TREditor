internal interface IExportPlugin
{
    string Id { get; }
    string Name { get; }
    string Extension { get; }
    string FileFilter { get; }

    // Returns the keys of unavailable textures that were replaced during export.
    string[] Export(Document document, TextureCatalog textures, string path);
}
