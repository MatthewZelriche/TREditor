using System;
using System.IO;
using Godot;
using File = System.IO.File;

internal sealed record GameConfiguration(string TextureDirectory, string ExportPluginId);

internal sealed class GameConfigurationPreferences
{
    private const string Section = "game_configuration";
    private const string TextureDirectoryKey = "texture_directory";
    private const string ExportPluginKey = "export_plugin";
    private readonly string _path;

    public GameConfiguration Current { get; private set; } =
        new(string.Empty, ExportPluginRegistry.NoneId);
    public event Action? Changed;

    public GameConfigurationPreferences(string path)
    {
        _path = ProjectSettings.GlobalizePath(path);
        using ConfigFile config = new();
        Error error = config.Load(_path);
        if (error == Error.Ok)
        {
            Variant directory = config.GetValue(Section, TextureDirectoryKey, string.Empty);
            Variant plugin = config.GetValue(Section, ExportPluginKey, ExportPluginRegistry.NoneId);
            Current = new GameConfiguration(
                directory.VariantType == Variant.Type.String
                    ? NormalizeDirectory(directory.AsString()) ?? string.Empty
                    : string.Empty,
                plugin.VariantType == Variant.Type.String
                    ? ExportPluginRegistry.Find(plugin.AsString())?.Id
                        ?? ExportPluginRegistry.NoneId
                    : ExportPluginRegistry.NoneId
            );
        }
        else if (error != Error.FileNotFound)
        {
            GD.PushWarning($"Could not load game configuration from {_path}: {error}");
        }
    }

    public string? SaveTextureDirectory(string path) => Save(path, Current.ExportPluginId);

    public string? Save(string path, string exportPluginId)
    {
        if (NormalizeDirectory(path) is not { } directory)
        {
            return "Enter an absolute folder path or leave it blank to clear the setting.";
        }
        GameConfiguration configuration = new(directory, exportPluginId);
        if (configuration == Current)
        {
            return null;
        }

        using ConfigFile config = new();
        config.SetValue(Section, TextureDirectoryKey, directory);
        config.SetValue(Section, ExportPluginKey, exportPluginId);
        string tempPath = Path.Combine(Path.GetDirectoryName(_path)!, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(tempPath, config.EncodeToText());
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception cleanupError)
                when (cleanupError is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning(
                    $"Could not remove the temporary preferences file: {cleanupError.Message}"
                );
            }
            return $"Could not save the game configuration. {exception.Message}";
        }

        Current = configuration;
        Changed?.Invoke();
        return null;
    }

    private static string? NormalizeDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }
        if (!Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception)
            when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
