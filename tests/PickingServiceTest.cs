using System;
using System.Threading.Tasks;
using Godot;
using GdUnit4;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class PickingServiceTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksAddedMeshAndReturnsItsDocumentId()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        DocumentSceneSynchronizer synchronizer = new(world, document);
        PickingService pickingService = synchronizer.Picking;
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );

        try
        {
            Guid meshId = document.AddMesh(mesh, Transform3D.Identity);
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            ObjectHitResult? result = pickingService.PickObject(
                new Ray(new Vector3(0f, 0f, 2f), Vector3.Forward)
            );

            AssertThat(result.HasValue).IsTrue();
            ObjectHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.Position).IsEqual(new Vector3(0f, 0f, 0.5f));
            AssertThat(hit.Normal).IsEqual(Vector3.Back);
            AssertThat(Mathf.IsEqualApprox(hit.Distance, 1.5f)).IsTrue();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksClosestMesh()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh farMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        using HalfEdgeMesh nearMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        document.AddMesh(farMesh, Transform3D.Identity);
        Guid nearId = document.AddMesh(
            nearMesh,
            new Transform3D(Basis.Identity, new Vector3(0f, 0f, 2f))
        );
        DocumentSceneSynchronizer synchronizer = new(world, document);
        PickingService pickingService = synchronizer.Picking;

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            ObjectHitResult? result = pickingService.PickObject(
                new Ray(new Vector3(0f, 0f, 5f), Vector3.Forward)
            );

            AssertThat(result.HasValue).IsTrue();
            AssertThat(result.GetValueOrDefault().MeshId).IsEqual(nearId);
            AssertThat(result.GetValueOrDefault().Position)
                .IsEqual(new Vector3(0f, 0f, 2.5f));
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task TracksTransformAndRemovalChanges()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = document.AddMesh(mesh, Transform3D.Identity);
        DocumentSceneSynchronizer synchronizer = new(world, document);
        PickingService pickingService = synchronizer.Picking;
        Ray originalRay = new(new Vector3(0f, 0f, 2f), Vector3.Forward);
        Ray movedRay = new(new Vector3(4f, 0f, 2f), Vector3.Forward);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(pickingService.PickObject(originalRay).HasValue).IsTrue();

            document.SetMeshTransform(
                meshId,
                new Transform3D(Basis.Identity, new Vector3(4f, 0f, 0f))
            );
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(pickingService.PickObject(originalRay).HasValue).IsFalse();
            AssertThat(pickingService.PickObject(movedRay)?.MeshId).IsEqual(meshId);

            document.RemoveMesh(meshId);
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(pickingService.PickObject(movedRay).HasValue).IsFalse();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task RebuildsEntriesWhenSynchronizerChanges()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document firstDocument = new();
        Document secondDocument = new();
        using HalfEdgeMesh firstMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        using HalfEdgeMesh secondMesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        firstDocument.AddMesh(firstMesh, Transform3D.Identity);
        Guid secondId = secondDocument.AddMesh(
            secondMesh,
            new Transform3D(Basis.Identity, new Vector3(4f, 0f, 0f))
        );
        DocumentSceneSynchronizer synchronizer = new(world, firstDocument);
        PickingService pickingService = synchronizer.Picking;
        Ray firstRay = new(new Vector3(0f, 0f, 2f), Vector3.Forward);
        Ray secondRay = new(new Vector3(4f, 0f, 2f), Vector3.Forward);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(pickingService.PickObject(firstRay).HasValue).IsTrue();

            synchronizer.Dispose();
            synchronizer = new DocumentSceneSynchronizer(world, secondDocument);
            pickingService = synchronizer.Picking;
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(pickingService.PickObject(firstRay).HasValue).IsFalse();
            AssertThat(pickingService.PickObject(secondRay)?.MeshId).IsEqual(secondId);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task MissesMeshesOutsideRay()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        document.AddMesh(mesh, Transform3D.Identity);
        DocumentSceneSynchronizer synchronizer = new(world, document);
        PickingService pickingService = synchronizer.Picking;

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(
                    pickingService
                        .PickObject(new Ray(new Vector3(0f, 2f, 2f), Vector3.Forward))
                        .HasValue
                )
                .IsFalse();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    public void HitsOriginPlane()
    {
        Ray ray = new(new Vector3(2f, 3f, -4f), new Vector3(0f, -2f, 0f));

        HitResult? result = PickingService.IntersectRayPlane(
            ray,
            Vector3.Zero,
            Vector3.Up
        );

        AssertThat(result.HasValue).IsTrue();
        HitResult hit = result.GetValueOrDefault();
        AssertThat(hit.Position).IsEqual(new Vector3(2f, 0f, -4f));
        AssertThat(hit.Normal).IsEqual(Vector3.Up);
        AssertThat(hit.Distance).IsEqual(3f);
    }

    [TestCase]
    public void MissesPlaneWhenRayIsParallel()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Forward);

        AssertThat(
                PickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
    }

    [TestCase]
    public void MissesPlaneWhenItIsBehindRay()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Up);

        AssertThat(
                PickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
    }

    [TestCase]
    public void IntersectsArbitraryInfinitePlane()
    {
        Ray ray = new(new Vector3(1f, 2f, 3f), new Vector3(1f, -1f, 0f));

        HitResult? result = PickingService.IntersectRayPlane(
            ray,
            new Vector3(0f, -2f, 0f),
            new Vector3(0f, 2f, 0f)
        );

        AssertThat(result.HasValue).IsTrue();
        HitResult hit = result.GetValueOrDefault();
        AssertThat(hit.Position).IsEqual(new Vector3(5f, -2f, 3f));
        AssertThat(hit.Normal).IsEqual(Vector3.Up);
        AssertThat(Mathf.IsEqualApprox(hit.Distance, Mathf.Sqrt(32f))).IsTrue();
    }

    [TestCase]
    public void RejectsParallelRayOrInvalidPlaneNormal()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Right);

        AssertThat(
                PickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
        AssertThat(
                PickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Zero).HasValue
            )
            .IsFalse();
    }
}
