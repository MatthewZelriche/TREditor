using System.Diagnostics;
using TREditor.Mesh;

internal sealed class ApplyFaceMaterialCommand(
    Document document,
    MeshSelectionGroup[] targets,
    uint materialId
) : Command
{
    private MeshPatch[]? _patches;

    public override string Name => "Apply Material to Faces";

    public override void Execute()
    {
        MeshRecording[] recordings = new MeshRecording[targets.Length];
        try
        {
            for (int index = 0; index < targets.Length; index++)
            {
                MeshSelectionGroup group = targets[index];
                HalfEdgeMesh mesh = document.GetMesh(group.MeshId);
                recordings[index] = mesh.BeginRecording();
                foreach (ulong id in group.ComponentIds)
                {
                    mesh.SetFaceMaterialId(new FaceID(id), materialId);
                }
            }

            _patches = new MeshPatch[targets.Length];
            for (int index = 0; index < recordings.Length; index++)
            {
                _patches[index] = recordings[index].Commit();
            }
        }
        finally
        {
            foreach (MeshRecording? recording in recordings)
            {
                recording?.Dispose();
            }
        }

        RefreshSurfaces();
    }

    public override void Undo()
    {
        Debug.Assert(_patches is not null);
        for (int index = 0; index < targets.Length; index++)
        {
            document.GetMesh(targets[index].MeshId).Revert(_patches[index]);
        }
        _patches = null;
        RefreshSurfaces();
    }

    private void RefreshSurfaces()
    {
        foreach (MeshSelectionGroup group in targets)
        {
            document.MarkMeshSurfaceDirty(group.MeshId);
        }
    }
}
