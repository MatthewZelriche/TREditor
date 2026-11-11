using System;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class TransformMeshCommandTest
{
    [TestCase]
    [RequireGodotRuntime]
    public void TransformsMultipleMeshesAndSupportsUndoAndRedo()
    {
        Session session = new(new Document());
        using HalfEdgeMesh firstMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        using HalfEdgeMesh secondMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Transform3D firstBefore = Transform3D.Identity;
        Transform3D secondBefore = new(Basis.Identity, Vector3.Right * 2f);
        Guid first = session.Document.AddMesh(firstMesh, firstBefore);
        Guid second = session.Document.AddMesh(secondMesh, secondBefore);
        Transform3D firstAfter = new(
            new Basis(Vector3.Up, Mathf.Pi / 2f).Scaled(Vector3.One * 2f),
            new Vector3(1f, 2f, 3f)
        );
        Transform3D secondAfter = new(
            Basis.FromScale(new Vector3(2f, 3f, 4f)),
            new Vector3(4f, 5f, 6f)
        );

        session.Commands.Execute(
            new TransformMeshCommand(
                session.Document,
                new[]
                {
                    new MeshTransformChange(first, firstBefore, firstAfter),
                    new MeshTransformChange(second, secondBefore, secondAfter),
                }
            )
        );

        AssertThat(session.Document.GetMeshTransform(first)).IsEqual(firstAfter);
        AssertThat(session.Document.GetMeshTransform(second)).IsEqual(secondAfter);
        AssertThat(session.Commands.NextUndo?.Name).IsEqual("Transform Meshes");

        session.Commands.Undo();
        AssertThat(session.Document.GetMeshTransform(first)).IsEqual(firstBefore);
        AssertThat(session.Document.GetMeshTransform(second)).IsEqual(secondBefore);

        session.Commands.Redo();
        AssertThat(session.Document.GetMeshTransform(first)).IsEqual(firstAfter);
        AssertThat(session.Document.GetMeshTransform(second)).IsEqual(secondAfter);
    }
}
