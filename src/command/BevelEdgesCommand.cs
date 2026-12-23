using System;
using System.Diagnostics;
using TREditor.Mesh;

internal sealed class BevelEdgesCommand(
    Document document,
    BevelTarget[] targets,
    BevelOptions options,
    BevelEdgesCommand? previous,
    MeshPatch[] patches
) : Command
{
    private MeshPatch[]? _patches = patches;

    public override string Name => "Bevel Edges";
    internal BevelTarget[] Targets { get; } = targets;
    internal BevelOptions Options { get; } = options;

    // The first execution receives the patches committed by the live preview.
    public override void Execute() => NotifyGeometryChanged();

    public override void Undo()
    {
        RevertGeometry();
        previous?.RestoreGeometry();
        NotifyGeometryChanged();
    }

    public override void Redo()
    {
        previous?.RevertGeometry();
        RestoreGeometry();
        NotifyGeometryChanged();
    }

    // Settings edits in the current tool can temporarily return to the pre-bevel geometry.
    internal void RevertGeometry()
    {
        Debug.Assert(_patches is not null);
        for (int index = 0; index < Targets.Length; index++)
        {
            Targets[index].Mesh.Revert(_patches[index]);
        }
        _patches = null;
    }

    internal void RestoreGeometry()
    {
        Debug.Assert(_patches is null);
        if (BevelRecording.TryBegin(Targets, Options, out BevelRecording? recording) is { } error)
        {
            throw new InvalidOperationException(error);
        }
        _patches = recording!.Commit();
    }

    private void NotifyGeometryChanged()
    {
        foreach (BevelTarget target in Targets)
        {
            document.MarkMeshGeometryDirty(target.MeshId);
        }
    }
}
