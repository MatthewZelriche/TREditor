using Godot;

// Saves app-wide tool options
// TODO: May want to re-architect this at some point.
// Eg ToolPreferences being a service locator, essentially just a map
// of tool type -> some abstract preference type that the Tool knows how
// to interpret. That way ToolPreferences doesn't need to know about specific tool
// options.
internal sealed class ToolPreferences
{
    private const string Section = "merge_vertices";
    private const string PositionKey = "position";
    private readonly string _path;
    private readonly ConfigFile _config = new();
    private VertexMergePosition _mergePosition = VertexMergePosition.Last;

    public ToolPreferences(string path)
    {
        _path = path;
        Error error = _config.Load(path);
        if (error == Error.Ok)
        {
            Variant saved = _config.GetValue(Section, PositionKey, (int)VertexMergePosition.Last);
            if (saved.VariantType == Variant.Type.Int)
            {
                long value = saved.AsInt64();
                if (
                    value
                    is >= (long)VertexMergePosition.First
                        and <= (long)VertexMergePosition.Centroid
                )
                {
                    _mergePosition = (VertexMergePosition)value;
                }
            }
        }
        else if (error != Error.FileNotFound)
        {
            GD.PushWarning($"Could not load tool options from {path}: {error}");
        }
    }

    public VertexMergePosition MergePosition
    {
        get => _mergePosition;
        set
        {
            if (_mergePosition == value)
            {
                return;
            }

            _mergePosition = value;
            _config.SetValue(Section, PositionKey, (int)value);
            Error error = _config.Save(_path);
            if (error != Error.Ok)
            {
                GD.PushWarning($"Could not save tool options to {_path}: {error}");
            }
        }
    }
}
