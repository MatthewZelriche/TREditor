using GdUnit4;
using Godot;
using TREditor.GDExtension;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class TRMeshInstance3DTest
{
    [TestCase]
    [RequireGodotRuntime]
    public void BuildsRenderMeshFromSource()
    {
        TRMesh source = TRMesh.CreateBox(new BoxDescription(Vector3.One));
        TRMeshInstance3D instance = new(source);

        AssertThat(instance.NativeNode.Mesh).IsNotNull();
        AssertThat(instance.NativeNode.Mesh.GetSurfaceCount()).IsEqual(1);
        AssertThat(instance.NativeNode.Mesh.GetFaces().Length).IsEqual(36);

        instance.NativeNode.Free();
    }
}
