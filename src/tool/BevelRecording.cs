using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

internal readonly record struct BevelTarget(
    MeshSelectionGroup Selection,
    HalfEdgeMesh Mesh,
    Basis Basis
)
{
    public Guid MeshId => Selection.MeshId;

    public string? Bevel(BevelOptions options) =>
        Mesh.BevelEdges(Selection.ComponentIds.AsSpan(), Basis, options);

    public string? FindWidthLimit(out float limit) =>
        Mesh.FindBevelWidthLimit(Selection.ComponentIds.AsSpan(), Basis, out limit);
}

// Owns a single bevel operation across all of its target meshes.
internal sealed class BevelRecording : IDisposable
{
    private readonly List<MeshRecording> _recordings = [];

    public BevelOptions Options { get; }

    private BevelRecording(BevelOptions options) => Options = options;

    public static string? TryBegin(
        BevelTarget[] targets,
        BevelOptions options,
        out BevelRecording? recording
    )
    {
        BevelRecording candidate = new(options);
        recording = null;
        try
        {
            foreach (BevelTarget target in targets)
            {
                candidate._recordings.Add(target.Mesh.BeginRecording());
                if (target.Bevel(options) is { } error)
                {
                    return error;
                }
            }
            recording = candidate;
            return null;
        }
        finally
        {
            if (recording is null)
            {
                candidate.Dispose();
            }
        }
    }

    public MeshPatch[] Commit()
    {
        MeshPatch[] patches = new MeshPatch[_recordings.Count];
        for (int index = 0; index < patches.Length; index++)
        {
            patches[index] = _recordings[index].Commit();
        }
        _recordings.Clear();
        return patches;
    }

    public void Dispose()
    {
        foreach (MeshRecording recording in _recordings)
        {
            recording.Rollback();
        }
        _recordings.Clear();
    }
}
