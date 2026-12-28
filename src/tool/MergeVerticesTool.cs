using System;
using Godot;
using TREditor.Mesh;

internal sealed class MergeVerticesTool(Session session, ToolPreferences preferences)
    : OneShotTool(AppActions.MergeVertices)
{
    internal override string RunHint =>
        $"Merge at {MergeVerticesSettings.PositionLabel(preferences.MergePosition)}.";

    internal override Control CreateOptionsPanel(Action changed)
    {
        PackedScene scene = GD.Load<PackedScene>(
            "res://src/ui/tool_settings_panels/MergeVerticesSettings.tscn"
        );
        MergeVerticesSettings settings = scene.Instantiate<MergeVerticesSettings>();
        settings.SetPosition(preferences.MergePosition);
        settings.PositionSelected += position =>
        {
            preferences.MergePosition = position;
            changed();
        };
        return settings;
    }

    internal override string? Execute()
    {
        SelectionState selection = session.Selection;
        if (selection.IsEmpty)
        {
            return "Select at least two vertices from one mesh.";
        }
        if (selection.MeshSelections.Length != 1)
        {
            return "Selected vertices must belong to one mesh.";
        }

        MeshSelectionGroup group = selection.MeshSelections[0];
        if (group.Count < 2)
        {
            return "Select at least one more vertex from the same mesh.";
        }

        HalfEdgeMesh? mesh = session.Document.FindMesh(group.MeshId);
        if (mesh is null)
        {
            return "The selected vertices are missing or stale and cannot be merged.";
        }
        foreach (ulong id in group.ComponentIds)
        {
            if (!mesh.ContainsVertex(new VertexID(id)))
            {
                return "The selected vertices are missing or stale and cannot be merged.";
            }
        }

        try
        {
            session.Commands.Execute(
                new MergeVerticesCommand(
                    session.Document,
                    selection,
                    mesh,
                    group,
                    preferences.MergePosition
                )
            );
            return null;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }
}
