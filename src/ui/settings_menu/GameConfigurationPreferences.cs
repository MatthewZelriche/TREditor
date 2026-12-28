using System;
using System.IO;
using Godot;
using File = System.IO.File;

internal sealed record GameConfiguration(string TextureDirectory);

internal sealed class GameConfigurationPreferences
{
    private const string Section = "game_configuration";
    private const string TextureDirectoryKey = "texture_directory";
    private readonly string _path;

    public GameConfiguration Current { get; private set; } = new(string.Empty);
    public event Action? Changed;

    public GameConfigurationPreferences(string path)
    {
        _path = ProjectSettings.GlobalizePath(path);
        using ConfigFile config = new();
        Error error = config.Load(_path);
        if (error == Error.Ok)
        {
            Variant saved = config.GetValue(Section, TextureDirectoryKey, string.Empty);
            if (
                saved.VariantType == Variant.Type.String
                && NormalizeDirectory(saved.AsString()) is { } directory
            )
            {
                Current = new GameConfiguration(directory);
            }
        }
        else if (error != Error.FileNotFound)
        {
            GD.PushWarning($"Could not load game configuration from {_path}: {error}");
        }
    }

    public string? SaveTextureDirectory(string path)
    {
        if (NormalizeDirectory(path) is not { } directory)
        {
            return "Enter an absolute folder path or leave it blank to clear the setting.";
        }
        if (directory == Current.TextureDirectory)
        {
            return null;
        }

        using ConfigFile config = new();
        config.SetValue(Section, TextureDirectoryKey, directory);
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
            return $"Could not save the texture folder. {exception.Message}";
        }

        Current = new GameConfiguration(directory);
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
