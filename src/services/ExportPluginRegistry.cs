using System;
using System.Collections.Generic;
using System.Linq;

internal static class ExportPluginRegistry
{
    public const string NoneId = "none";

    public static IReadOnlyList<IExportPlugin> Available { get; } =
        Array.AsReadOnly<IExportPlugin>([new GodotMapExporter()]);

    public static IExportPlugin? Find(string id) =>
        Available.FirstOrDefault(plugin => plugin.Id == id);
}
