using System;
using System.IO;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class DocumentTest
{
    private const string DocumentPath = "user://document_test.treditor";

    [After]
    public void DeleteDocument()
    {
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(DocumentPath));
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SaveAndLoadRoundTripsMeshesAndTransforms()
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

        document.Serialize(DocumentPath);
        Document loaded = Document.Deserialize(DocumentPath);

        AssertThat(loaded.MeshCount).IsEqual(2);
        AssertThat(loaded.GetMeshTransform(box)).IsEqual(boxTransform);
        AssertThat(loaded.GetMeshTransform(cylinder)).IsEqual(cylinderTransform);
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
        document.Serialize(DocumentPath);

        byte[] bytes = Godot.FileAccess.GetFileAsBytes(DocumentPath);
        int meshOffset = bytes.AsSpan().IndexOf("TRHEMESH"u8);
        AssertThat(meshOffset >= 0).IsTrue();
        bytes[meshOffset + 32] ^= 0xff;
        using (
            Godot.FileAccess file = Godot.FileAccess.Open(
                DocumentPath,
                Godot.FileAccess.ModeFlags.Write
            )
        )
        {
            file.StoreBuffer(bytes);
        }

        bool rejected = false;
        try
        {
            Document.Deserialize(DocumentPath);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        AssertThat(rejected).IsTrue();
    }
}
