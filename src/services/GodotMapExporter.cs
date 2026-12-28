using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TREditor.Mesh;

internal sealed class GodotMapExporter : IExportPlugin
{
    public string Id => "godot";
    public string Name => "Godot";
    public string Extension => ".tscn";
    public string FileFilter => $"*{Extension};Godot Scene";

    public string[] Export(Document document, TextureCatalog textures, string path)
    {
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"Choose a file with the {Extension} extension.");
        }

        path = Path.GetFullPath(ProjectSettings.GlobalizePath(path));
        Node3D root = new() { Name = Path.GetFileNameWithoutExtension(path).ValidateNodeName() };
        SortedSet<string> missingTextures = new(StringComparer.Ordinal);
        Dictionary<uint, StandardMaterial3D> materials = [];
        StandardMaterial3D grayMaterial = new() { AlbedoColor = new Color("#B8B8B8") };
        List<Vector3> collisionFaces = [];
        try
        {
            foreach ((Guid id, DocumentMesh entry) in document.GetMeshes())
            {
                TriangulatedMesh triangulated = entry.Mesh.Triangulate();
                if (triangulated.ToArrayMesh(entry.Mesh, GetMaterial) is not { } mesh)
                {
                    continue;
                }

                MeshInstance3D instance = new()
                {
                    Name = $"Mesh_{id:N}",
                    Mesh = mesh,
                    Transform = entry.Transform,
                };
                root.AddChild(instance);
                instance.Owner = root;
                AddCollisionFaces(collisionFaces, triangulated, entry.Transform);
            }

            if (collisionFaces.Count == 0)
            {
                throw new InvalidDataException("The map has no usable triangles to export.");
            }

            StaticBody3D body = new() { Name = "WorldCollision" };
            CollisionShape3D collision = new()
            {
                Name = "CollisionShape3D",
                Shape = new ConcavePolygonShape3D
                {
                    BackfaceCollision = true,
                    Data = [.. collisionFaces],
                },
            };
            root.AddChild(body);
            body.Owner = root;
            body.AddChild(collision);
            collision.Owner = root;

            using PackedScene scene = new();
            Error error = scene.Pack(root);
            if (error != Error.Ok)
            {
                throw new IOException($"Could not pack the Godot scene. {error}.");
            }
            SaveScene(scene, path);
        }
        finally
        {
            root.Free();
        }

        return [.. missingTextures];

        Material GetMaterial(uint id)
        {
            if (id == MaterialTable.DefaultMaterialId)
            {
                return grayMaterial;
            }
            if (materials.TryGetValue(id, out StandardMaterial3D? material))
            {
                return material;
            }

            string key = document.Materials.GetKey(id)!;
            using Image image = new();
            if (textures.TryLoadBaseColor(key, image))
            {
                PortableCompressedTexture2D texture = new() { KeepCompressedBuffer = true };
                texture.CreateFromImage(
                    image,
                    PortableCompressedTexture2D.CompressionMode.Lossless
                );
                material = new StandardMaterial3D
                {
                    ResourceName = key,
                    AlbedoTexture = texture,
                    TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                    TextureRepeat = true,
                };
            }
            else
            {
                missingTextures.Add(key);
                material = grayMaterial;
            }
            materials.Add(id, material);
            return material;
        }
    }

    private static void AddCollisionFaces(
        List<Vector3> faces,
        TriangulatedMesh mesh,
        Transform3D transform
    )
    {
        // Bake object transforms so the physics body and shape have unit scale.
        bool mirrored = transform.Basis.Determinant() < 0f;
        for (int index = 0; index < mesh.Indices.Length; index += 3)
        {
            Vector3 first = transform * mesh.Vertices[mesh.Indices[index]];
            Vector3 second = transform * mesh.Vertices[mesh.Indices[index + 1]];
            Vector3 third = transform * mesh.Vertices[mesh.Indices[index + 2]];
            Vector3 cross = (second - first).Cross(third - first);
            if (!cross.IsFinite() || cross == Vector3.Zero)
            {
                continue;
            }

            faces.Add(first);
            faces.Add(mirrored ? third : second);
            faces.Add(mirrored ? second : third);
        }
    }

    private static void SaveScene(PackedScene scene, string path)
    {
        string temporaryPath = Path.Combine(
            Path.GetDirectoryName(path)!,
            $"{Path.GetRandomFileName()}.tscn"
        );
        try
        {
            Error error = ResourceSaver.Save(scene, temporaryPath);
            if (error != Error.Ok)
            {
                throw new IOException($"Could not write the Godot scene. {error}.");
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanupError)
                when (cleanupError is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"Could not remove the temporary export: {cleanupError.Message}");
            }
            throw;
        }
    }
}
