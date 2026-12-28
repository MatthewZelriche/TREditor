using System;
using System.IO;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;
using GodotDictionary = Godot.Collections.Dictionary;

namespace TREditor.Tests;

[TestSuite]
public sealed class DocumentTest
{
    private readonly string _documentPath = Path.Combine(
        Path.GetTempPath(),
        $"treditor_document_test_{Guid.NewGuid():N}.treditor"
    );

    [After]
    public void DeleteDocument()
    {
        File.Delete(_documentPath);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SaveAndLoadRoundTripsMeshesTransformsAndMaterials()
    {
        Document document = new();
        Transform3D boxTransform = new(Basis.Identity, new Vector3(1f, 2f, 3f));
        Transform3D cylinderTransform = new(Basis.FromScale(Vector3.One * 2f), Vector3.Zero);
        Guid box = document.AddMesh(
            PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One)),
            boxTransform
        );
        Guid cylinder = document.AddMesh(
            PrimitiveMeshFactory.CreateCylinder(new CylinderDescription(1f, 2f, 8)),
            cylinderTransform
        );
        uint wall = document.Materials.GetOrAddId("walls/tile.png");
        uint floor = document.Materials.GetOrAddId("floors/tile.png");
        FaceID first = new(0);
        FaceID second = new(1);
        document.GetMesh(box).SetFaceMaterialId(first, wall);
        document.GetMesh(box).SetFaceMaterialId(second, floor);
        document.GetMesh(cylinder).SetFaceMaterialId(first, wall);

        document.Serialize(_documentPath);
        Document loaded = Document.Deserialize(_documentPath);

        AssertThat(loaded.MeshCount).IsEqual(2);
        AssertThat(loaded.GetMeshTransform(box)).IsEqual(boxTransform);
        AssertThat(loaded.GetMeshTransform(cylinder)).IsEqual(cylinderTransform);
        AssertThat(loaded.Materials.GetKey(wall)).IsEqual("walls/tile.png");
        AssertThat(loaded.Materials.GetKey(floor)).IsEqual("floors/tile.png");
        AssertThat(loaded.Materials.GetKey(0)).IsNull();
        AssertThat(loaded.Materials.GetOrAddId("walls/tile.png") == wall).IsTrue();
        AssertThat(loaded.GetMesh(box).GetFaceMaterialId(first) == wall).IsTrue();
        AssertThat(loaded.GetMesh(box).GetFaceMaterialId(second) == floor).IsTrue();
        AssertThat(loaded.GetMesh(cylinder).GetFaceMaterialId(second) == 0).IsTrue();
        foreach (Guid id in new[] { box, cylinder })
        {
            AssertThat(
                    loaded
                        .GetMesh(id)
                        .Serialize()
                        .AsSpan()
                        .SequenceEqual(document.GetMesh(id).Serialize())
                )
                .IsTrue();
        }

        loaded.Serialize(_documentPath);
        Document reopened = Document.Deserialize(_documentPath);
        AssertThat(reopened.Materials.GetKey(wall)).IsEqual("walls/tile.png");
        AssertThat(reopened.GetMesh(box).GetFaceMaterialId(first) == wall).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LoadRejectsCorruptMeshData()
    {
        Document document = new();
        document.AddMesh(
            PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One)),
            Transform3D.Identity
        );
        document.Serialize(_documentPath);

        byte[] bytes = Godot.FileAccess.GetFileAsBytes(_documentPath);
        int meshOffset = bytes.AsSpan().IndexOf("TRHEMESH"u8);
        AssertThat(meshOffset >= 0).IsTrue();
        bytes[meshOffset + 32] ^= 0xff;
        using (
            Godot.FileAccess file = Godot.FileAccess.Open(
                _documentPath,
                Godot.FileAccess.ModeFlags.Write
            )
        )
        {
            file.StoreBuffer(bytes);
        }

        bool rejected = false;
        try
        {
            Document.Deserialize(_documentPath);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        AssertThat(rejected).IsTrue();
    }

    [TestCase("unknown material ID")]
    [TestCase("duplicate material key")]
    [TestCase("invalid material key")]
    [RequireGodotRuntime]
    public void LoadRejectsInvalidMaterialData(string reason)
    {
        Document document = new();
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        document.AddMesh(mesh, Transform3D.Identity);
        mesh.SetFaceMaterialId(new FaceID(0), document.Materials.GetOrAddId("walls/tile.png"));
        document.Serialize(_documentPath);

        GodotDictionary saved;
        using (
            Godot.FileAccess file = Godot.FileAccess.Open(
                _documentPath,
                Godot.FileAccess.ModeFlags.Read
            )
        )
        {
            saved = file.GetVar().AsGodotDictionary();
        }
        string[] materialKeys = reason switch
        {
            "duplicate material key" => ["walls/tile.png", "walls/tile.png"],
            "invalid material key" => ["../walls/tile.png"],
            _ => [],
        };
        saved["materials"] = materialKeys;
        using (
            Godot.FileAccess file = Godot.FileAccess.Open(
                _documentPath,
                Godot.FileAccess.ModeFlags.Write
            )
        )
        {
            file.StoreVar(saved);
        }

        try
        {
            Document.Deserialize(_documentPath);
            AssertThat(false)
                .OverrideFailureMessage("Expected invalid material data to be rejected.")
                .IsTrue();
        }
        catch (InvalidDataException exception)
        {
            AssertThat(exception.Message).Contains(reason);
        }
    }
}
