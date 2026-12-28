using System;
using System.IO;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class GodotMapExporterTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task SceneEmbedsMaterialsAndBlocksCapsulesOnBothSidesOfAMirroredWall()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("treditor_godot_export_");
        Node3D? root = null;
        try
        {
            string texturePath = Path.Combine(temp.FullName, "brick.png");
            using Image image = Image.CreateEmpty(8, 4, false, Image.Format.Rgba8);
            image.Fill(Colors.Red);
            AssertThat(image.SavePng(texturePath)).IsEqual(Error.Ok);
            TextureCatalog textures = new();
            textures.Rescan(temp.FullName);

            using HalfEdgeMesh wall = new();
            VertexID a = wall.AddVertex(new Vector3(-2, -2, 0));
            VertexID b = wall.AddVertex(new Vector3(0, -2, 0));
            VertexID c = wall.AddVertex(new Vector3(0, 2, 0));
            VertexID d = wall.AddVertex(new Vector3(-2, 2, 0));
            VertexID e = wall.AddVertex(new Vector3(2, -2, 0));
            VertexID f = wall.AddVertex(new Vector3(2, 2, 0));
            FaceID brickFace = wall.AddFace(
                [a, b, c, d],
                [Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down]
            );
            FaceID missingFace = wall.AddFace([b, e, f, c]);
            Document document = new();
            wall.SetFaceMaterialId(brickFace, document.Materials.GetOrAddId("brick.png"));
            wall.SetFaceMaterialId(missingFace, document.Materials.GetOrAddId("missing.png"));
            Transform3D transform = new(
                Basis.FromScale(new Vector3(-2, 1.5f, 1)),
                new Vector3(3, 2, -4)
            );
            Guid meshId = document.AddMesh(wall, transform);

            string path = Path.Combine(temp.FullName, "test-level.tscn");
            IExportPlugin exporter = ExportPluginRegistry.Find("godot")!;
            string[] missing = exporter.Export(document, textures, path);
            AssertThat(missing).ContainsExactly("missing.png");
            System.IO.File.Delete(texturePath);
            AssertThat(Directory.GetFiles(temp.FullName)).ContainsExactly(path);
            AssertThat(ResourceLoader.GetDependencies(path)).IsEmpty();

            using PackedScene scene = ResourceLoader.Load<PackedScene>(
                path,
                cacheMode: ResourceLoader.CacheMode.Ignore
            );
            root = scene.Instantiate<Node3D>();
            MeshInstance3D instance = root.GetNode<MeshInstance3D>($"Mesh_{meshId:N}");
            AssertThat(instance.Transform).IsEqual(transform);
            AssertThat(instance.Mesh.GetSurfaceCount()).IsEqual(2);
            StandardMaterial3D brick = (StandardMaterial3D)instance.Mesh.SurfaceGetMaterial(0);
            AssertThat(brick.AlbedoTexture.GetSize()).IsEqual(new Vector2(8, 4));
            StandardMaterial3D fallback = (StandardMaterial3D)instance.Mesh.SurfaceGetMaterial(1);
            AssertThat(fallback.AlbedoTexture is null).IsTrue();
            AssertThat(fallback.AlbedoColor).IsEqual(new Color("#B8B8B8"));

            StaticBody3D body = root.GetNode<StaticBody3D>("WorldCollision");
            AssertThat(body.Transform).IsEqual(Transform3D.Identity);
            AssertThat(body.CollisionLayer).IsEqual(1u);
            ConcavePolygonShape3D shape = (ConcavePolygonShape3D)
                body.GetNode<CollisionShape3D>("CollisionShape3D").Shape;
            AssertThat(shape.BackfaceCollision).IsTrue();
            AssertThat(shape.Data.Length).IsEqual(12);

            CharacterBody3D front = AddCapsule(root, new Vector3(5, 2.5f, -2));
            CharacterBody3D back = AddCapsule(root, new Vector3(5, 1.5f, -6));
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            tree.Root.AddChild(root);
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(
                    front.MoveAndCollide(Vector3.Forward * 3, testOnly: true)?.GetCollider() == body
                )
                .IsTrue();
            AssertThat(back.MoveAndCollide(Vector3.Back * 3, testOnly: true)?.GetCollider() == body)
                .IsTrue();
        }
        finally
        {
            root?.Free();
            temp.Delete(recursive: true);
        }
    }

    private static CharacterBody3D AddCapsule(Node3D root, Vector3 position)
    {
        CharacterBody3D player = new() { Position = position };
        player.AddChild(
            new CollisionShape3D
            {
                Shape = new CapsuleShape3D { Radius = 0.25f, Height = 1 },
            }
        );
        root.AddChild(player);
        return player;
    }
}
