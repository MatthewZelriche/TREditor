using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class EditorVisualServiceTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task HighlightsOneFaceAndClearsIt()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D visualRoot = new();
        TestMainViewportArea viewportArea = new();
        tree.Root.AddChild(visualRoot);
        tree.Root.AddChild(viewportArea);
        EditorVisualService visuals = new(visualRoot, viewportArea);
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(2f, 4f, 6f))
        );
        Transform3D transform = new(Basis.Identity, new Vector3(3f, 4f, 5f));
        try
        {
            visuals.HighlightFace(mesh, new FaceID(0), transform);

            MeshInstance3D highlight = visualRoot.GetNode<MeshInstance3D>("FaceHighlight");
            StandardMaterial3D material = (StandardMaterial3D)highlight.MaterialOverride;
            AssertThat(highlight.Transform).IsEqual(transform);
            AssertThat(highlight.Mesh.GetFaces().Length).IsEqual(6);
            AssertThat(highlight.CastShadow)
                .IsEqual(GeometryInstance3D.ShadowCastingSetting.Off);
            AssertThat(material.AlbedoColor.A).IsLess(1f);
            AssertThat(material.Transparency)
                .IsEqual(BaseMaterial3D.TransparencyEnum.Alpha);
            AssertThat(material.ShadingMode)
                .IsEqual(BaseMaterial3D.ShadingModeEnum.Unshaded);
            AssertThat(material.NoDepthTest).IsFalse();

            visuals.ClearFaceHighlight();

            AssertThat(visualRoot.GetChildCount()).IsEqual(0);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        finally
        {
            visuals.Dispose();
            viewportArea.Free();
            visualRoot.Free();
        }
    }

    private sealed partial class TestMainViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
