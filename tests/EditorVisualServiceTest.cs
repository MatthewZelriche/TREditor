using System;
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
            visuals.ShowFaceHighlights(
                new[] { new FaceHighlightVisual(mesh, new FaceID(0), transform) }
            );

            MeshInstance3D highlight = visualRoot.GetNode<MeshInstance3D>(
                "FaceHighlights/FaceHighlight0"
            );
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

            visuals.ClearComponentHighlights();

            AssertThat(visualRoot.GetChildCount()).IsEqual(0);

            visuals.ShowVertexHighlights(
                new[]
                {
                    new VertexHighlightVisual(Guid.NewGuid(), 1, Vector3.Zero, false),
                    new VertexHighlightVisual(
                        Guid.NewGuid(),
                        2,
                        new Vector3(1f, 2f, 3f),
                        true
                    ),
                }
            );
            MultiMeshInstance3D vertices = visualRoot.GetNode<MultiMeshInstance3D>(
                "VertexHighlights/VertexHighlight"
            );
            AssertThat(vertices.Multimesh.InstanceCount).IsEqual(2);
            AssertThat(vertices.Multimesh.UseColors).IsTrue();
            AssertThat(vertices.Multimesh.UseCustomData).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);
            ShaderMaterial vertexMaterial = (ShaderMaterial)vertices.MaterialOverride;
            AssertThat(vertexMaterial.Shader.Code.Contains("VIEWPORT_SIZE")).IsTrue();
            AssertThat(vertexMaterial.GetShaderParameter("preserve_y_axis").AsBool())
                .IsFalse();
            AssertThat(vertices.ExtraCullMargin).IsEqual(1_000f);

            visuals.ShowEdgeHighlights(
                new[]
                {
                    new EdgeHighlightVisual(
                        Guid.NewGuid(),
                        1,
                        Vector3.Zero,
                        Vector3.One,
                        false
                    ),
                    new EdgeHighlightVisual(
                        Guid.NewGuid(),
                        2,
                        Vector3.Right,
                        Vector3.One,
                        true
                    ),
                }
            );
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsFalse();
            MultiMeshInstance3D edges = visualRoot.GetNode<MultiMeshInstance3D>(
                "EdgeHighlights/EdgeHighlight"
            );
            AssertThat(edges.Multimesh.InstanceCount).IsEqual(2);
            AssertThat(edges.Multimesh.UseColors).IsTrue();
            AssertThat(edges.Multimesh.UseCustomData).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);
            ShaderMaterial edgeMaterial = (ShaderMaterial)edges.MaterialOverride;
            AssertThat(edgeMaterial.GetShaderParameter("preserve_y_axis").AsBool())
                .IsTrue();

            visuals.ClearComponentHighlights();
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
