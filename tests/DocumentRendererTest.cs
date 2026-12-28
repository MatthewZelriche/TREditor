using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed partial class DocumentRendererTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task MixedSurfacesKeepFacePickingAndHighlightsThroughEditsAndRescans()
    {
        DirectoryInfo textures = Directory.CreateTempSubdirectory("treditor_render_textures_");
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        MainViewportArea viewportArea = new TestViewportArea();
        tree.Root.AddChild(world);
        tree.Root.AddChild(viewportArea);
        try
        {
            string firstPath = Path.Combine(textures.FullName, "first.png");
            string secondPath = Path.Combine(textures.FullName, "second.png");
            using Image image = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            image.Fill(Colors.Red);
            AssertThat(image.SavePng(firstPath)).IsEqual(Error.Ok);
            image.Fill(Colors.Blue);
            AssertThat(image.SavePng(secondPath)).IsEqual(Error.Ok);

            TextureCatalog catalog = new();
            catalog.Rescan(textures.FullName);
            Document document = new();
            uint firstMaterial = document.Materials.GetOrAddId("first.png");
            uint secondMaterial = document.Materials.GetOrAddId("second.png");
            using HalfEdgeMesh mesh = new();
            VertexID a = mesh.AddVertex(new Vector3(0, 0, 0));
            VertexID b = mesh.AddVertex(new Vector3(2, 0, 0));
            VertexID c = mesh.AddVertex(new Vector3(2, 2, 0));
            VertexID d = mesh.AddVertex(new Vector3(1, 1, 0));
            VertexID e = mesh.AddVertex(new Vector3(0, 2, 0));
            VertexID f = mesh.AddVertex(new Vector3(3, 0, 0));
            VertexID g = mesh.AddVertex(new Vector3(3, 2, 0));
            VertexID h = mesh.AddVertex(new Vector3(4, 0, 0));
            VertexID i = mesh.AddVertex(new Vector3(4, 2, 0));
            FaceID first = mesh.AddFace(
                [a, b, c, d, e],
                [new(0, 0), new(2, 0), new(2, 2), new(1, 1), new(0, 2)]
            );
            FaceID second = mesh.AddFace([b, f, g, c]);
            FaceID third = mesh.AddFace([f, h, i, g]);
            mesh.SetFaceMaterialId(first, firstMaterial);
            mesh.SetFaceMaterialId(second, secondMaterial);
            Guid meshId = document.AddMesh(mesh, Transform3D.Identity);

            using EditorVisualService visuals = new(world, viewportArea);
            using DocumentSceneSynchronizer scene = new(world, document, visuals, catalog);
            MeshInstance3D instance = world.GetNode<MeshInstance3D>($"Mesh_{meshId:N}");
            ArrayMesh renderMesh = (ArrayMesh)instance.Mesh;
            AssertThat(instance.MaterialOverride is null).IsTrue();
            AssertThat(renderMesh.GetSurfaceCount()).IsEqual(3);
            AssertSurfaceMatchesFace(renderMesh, 0, mesh, first);
            AssertSurfaceMatchesFace(renderMesh, 1, mesh, second);
            AssertSurfaceMatchesFace(renderMesh, 2, mesh, third);
            AssertThat(renderMesh.SurfaceGetArrayLen(0)).IsEqual(5);
            AssertThat(renderMesh.SurfaceGetArrayLen(1)).IsEqual(4);

            ShaderMaterial firstSurface = (ShaderMaterial)renderMesh.SurfaceGetMaterial(0);
            ShaderMaterial secondSurface = (ShaderMaterial)renderMesh.SurfaceGetMaterial(1);
            ShaderMaterial defaultSurface = (ShaderMaterial)renderMesh.SurfaceGetMaterial(2);
            Texture2D firstTexture = GetTexture(firstSurface)!;
            AssertThat(firstTexture is not null && GetTexture(secondSurface) is not null).IsTrue();
            AssertThat(firstTexture != GetTexture(secondSurface)).IsTrue();
            AssertThat(defaultSurface.GetShaderParameter("base_color").AsColor())
                .IsEqual(new Color("#B8B8B8"));

            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertFacePicks(scene, first, second, third);
            visuals.ShowMeshFaces(
                document,
                [new(meshId, [first.Value, second.Value, third.Value])]
            );
            string highlightPath = $"FaceHighlights/FaceHighlight_{meshId:N}";
            MeshInstance3D highlight = world.GetNode<MeshInstance3D>(highlightPath);
            AssertThat(highlight.Mesh.GetFaces().AsSpan().SequenceEqual(renderMesh.GetFaces()))
                .IsTrue();

            using (MeshRecording recording = mesh.BeginRecording())
            {
                mesh.SetFaceMaterialId(third, firstMaterial);
                MeshPatch patch = recording.Commit();
                document.MarkMeshSurfaceDirty(meshId);

                renderMesh = (ArrayMesh)instance.Mesh;
                AssertThat(renderMesh.GetSurfaceCount()).IsEqual(2);
                AssertThat(renderMesh.SurfaceGetMaterial(0) == firstSurface).IsTrue();
                AssertThat(GetTexture(firstSurface) == firstTexture).IsTrue();
                AssertThat(renderMesh.SurfaceGetArrayLen(0)).IsEqual(9);
                using Godot.Collections.Array arrays = renderMesh.SurfaceGetArrays(0);
                AssertThat(arrays[(int)Godot.Mesh.ArrayType.TexUV].AsVector2Array())
                    .Contains(new Vector2(2f, 2f));

                mesh.Revert(patch);
                document.MarkMeshSurfaceDirty(meshId);
            }

            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertFacePicks(scene, first, second, third);
            AssertThat(world.GetNode<MeshInstance3D>(highlightPath) == highlight).IsTrue();
            renderMesh = (ArrayMesh)instance.Mesh;
            AssertThat(renderMesh.GetSurfaceCount()).IsEqual(3);
            AssertSurfaceMatchesFace(renderMesh, 0, mesh, first);

            File.Delete(firstPath);
            catalog.Rescan(textures.FullName);
            AssertThat(firstSurface.GetShaderParameter("missing_texture").AsBool()).IsTrue();
            AssertThat(GetTexture(firstSurface) is null).IsTrue();
            AssertThat(secondSurface.GetShaderParameter("missing_texture").AsBool()).IsFalse();
            AssertThat(instance.Mesh == renderMesh).IsTrue();

            AssertThat(image.SavePng(firstPath)).IsEqual(Error.Ok);
            catalog.Rescan(textures.FullName);
            AssertThat(firstSurface.GetShaderParameter("missing_texture").AsBool()).IsFalse();
            AssertThat(GetTexture(firstSurface) is { } restored && restored != firstTexture)
                .IsTrue();
            AssertThat(instance.Mesh == renderMesh).IsTrue();
            AssertFacePicks(scene, first, second, third);
        }
        finally
        {
            world.Free();
            viewportArea.Free();
            textures.Delete(recursive: true);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void AssertSurfaceMatchesFace(
        ArrayMesh renderMesh,
        int surface,
        HalfEdgeMesh mesh,
        FaceID face
    )
    {
        TriangulatedMesh triangulated = mesh.Triangulate(face);
        using Godot.Collections.Array arrays = renderMesh.SurfaceGetArrays(surface);
        Vector3[] vertices = arrays[(int)Godot.Mesh.ArrayType.Vertex].AsVector3Array();
        Vector2[] uvs = arrays[(int)Godot.Mesh.ArrayType.TexUV].AsVector2Array();
        int[] indices = arrays[(int)Godot.Mesh.ArrayType.Index].AsInt32Array();
        AssertThat(indices.Select(index => vertices[index]))
            .ContainsExactly(
                triangulated.Indices.Select(index => triangulated.Vertices[index]).ToArray()
            );
        AssertThat(indices.Select(index => uvs[index]))
            .ContainsExactly(
                triangulated.Indices.Select(index => triangulated.UVs[index]).ToArray()
            );
    }

    private static Texture2D? GetTexture(ShaderMaterial material) =>
        material.GetShaderParameter("base_color_texture").AsGodotObject() as Texture2D;

    private static void AssertFacePicks(
        DocumentSceneSynchronizer scene,
        FaceID first,
        FaceID second,
        FaceID third
    )
    {
        AssertThat(
                scene
                    .Picking.PickFace(new Ray(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward))
                    ?.ComponentId
            )
            .IsEqual(first.Value);
        AssertThat(
                scene
                    .Picking.PickFace(new Ray(new Vector3(2.5f, 0.5f, 2f), Vector3.Forward))
                    ?.ComponentId
            )
            .IsEqual(second.Value);
        AssertThat(
                scene
                    .Picking.PickFace(new Ray(new Vector3(3.5f, 0.5f, 2f), Vector3.Forward))
                    ?.ComponentId
            )
            .IsEqual(third.Value);
    }

    private sealed partial class TestViewportArea : MainViewportArea
    {
        public override void _Ready() { }
    }
}
