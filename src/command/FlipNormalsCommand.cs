using System;
using System.Diagnostics;
using TREditor.Mesh;

internal sealed class FlipNormalsCommand(Document document, Guid[] meshIds) : Command
{
    private readonly MeshPatch?[] _patches = new MeshPatch?[meshIds.Length];

    public override string Name => "Flip Normals";

    public override void Execute()
    {
        for (int index = 0; index < meshIds.Length; index++)
        {
            _patches[index] = document.GetMesh(meshIds[index]).FlipNormals();
        }

        NotifyGeometryChanged();
    }

    public override void Undo()
    {
        for (int index = meshIds.Length - 1; index >= 0; index--)
        {
            MeshPatch? patch = _patches[index];
            Debug.Assert(patch is not null);
            document.GetMesh(meshIds[index]).Revert(patch);
            _patches[index] = null;
        }

        NotifyGeometryChanged();
    }

    private void NotifyGeometryChanged()
    {
        foreach (Guid meshId in meshIds)
        {
            document.MarkMeshGeometryDirty(meshId);
        }
    }
}
