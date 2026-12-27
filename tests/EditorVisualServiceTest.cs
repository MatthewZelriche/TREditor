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
    public async Task HighlightsPublishedFacesAndClearsThem()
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
        using HalfEdgeMesh preview = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(3f, 5f, 7f))
        );
        Transform3D transform = new(Basis.Identity, new Vector3(3f, 4f, 5f));
        Document document = new();
        Guid meshId = document.AddMesh(mesh, transform);
        Guid otherId = document.AddMesh(mesh, Transform3D.Identity);
        try
        {
            visuals.UpdateFaceHighlightGeometry(meshId, preview.Triangulate());
            visuals.UpdateFaceHighlightGeometry(otherId, mesh.Triangulate());
            visuals.ShowMeshFaces(document, [new(meshId, [0]), new(otherId, [0])]);

            Node3D faceHighlights = visualRoot.GetNode<Node3D>("FaceHighlights");
            AssertThat(faceHighlights.GetChildCount()).IsEqual(2);
            MeshInstance3D highlight = faceHighlights.GetNode<MeshInstance3D>($"FaceHighlight_{meshId:N}");
            MeshInstance3D other = faceHighlights.GetNode<MeshInstance3D>($"FaceHighlight_{otherId:N}");
            StandardMaterial3D material = (StandardMaterial3D)highlight.MaterialOverride;
            AssertThat(highlight.Transform).IsEqual(transform);
            AssertThat(other.Transform).IsEqual(Transform3D.Identity);
            Vector3[] previewTriangles = preview.Triangulate(new FaceID(0)).ToArrayMesh()!.GetFaces();
            Vector3[] documentTriangles = mesh.Triangulate(new FaceID(0)).ToArrayMesh()!.GetFaces();
            AssertThat(highlight.Mesh.GetFaces().AsSpan().SequenceEqual(previewTriangles)).IsTrue();
            AssertThat(other.Mesh.GetFaces().AsSpan().SequenceEqual(documentTriangles)).IsTrue();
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

            visuals.UpdateMeshEdges(meshId, mesh, transform);
            HalfEdgeMesh.EdgesView.Enumerator meshEdges = mesh.Edges().GetEnumerator();
            AssertThat(meshEdges.MoveNext()).IsTrue();
            ulong edgeId = meshEdges.Current.Id;
            visuals.ShowEdgeHighlights((_, id) => id == edgeId);
            AssertThat(visualRoot.HasNode("VertexHighlights")).IsFalse();
            MultiMeshInstance3D edges = visualRoot.GetNode<MultiMeshInstance3D>(
                $"MeshEdges_{meshId:N}"
            );
            AssertThat(edges.Multimesh.InstanceCount).IsEqual(12);
            AssertThat(edges.Multimesh.UseColors).IsTrue();
            AssertThat(edges.Multimesh.UseCustomData).IsTrue();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(1);
            ShaderMaterial edgeMaterial = (ShaderMaterial)edges.MaterialOverride;
            AssertThat(edgeMaterial.GetShaderParameter("preserve_y_axis").AsBool())
                .IsTrue();

            visuals.ClearComponentHighlights();
            AssertThat(visuals.ActiveComponentHighlightCount).IsEqual(0);
            AssertThat(edges.IsInsideTree()).IsTrue();
            visuals.RemoveMeshEdges(meshId);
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
