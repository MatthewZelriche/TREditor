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
            AssertThat(hit.FaceIndex >= 0).IsTrue();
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
    [RequireGodotRuntime]
    public async Task PicksVertexWithRaySphereIntersection()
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

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            ComponentHitResult? result = synchronizer.Picking.PickVertex(
                new Ray(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward)
            );

            AssertThat(result.HasValue).IsTrue();
            ComponentHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.ComponentId).IsEqual(6UL);
            AssertThat(hit.Position.IsEqualApprox(new Vector3(0.5f, 0.5f, 0.6f)))
                .IsTrue();
            AssertThat(hit.Normal).IsEqual(Vector3.Back);
            AssertThat(Mathf.IsEqualApprox(hit.Distance, 1.4f)).IsTrue();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksEdgeWithRayCapsuleIntersection()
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
        ulong expectedEdgeId = FindEdge(mesh, 7UL, 6UL).Id;

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            ComponentHitResult? result = synchronizer.Picking.PickEdge(
                new Ray(new Vector3(0f, 0.5f, 2f), Vector3.Forward)
            );

            AssertThat(result.HasValue).IsTrue();
            ComponentHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.ComponentId).IsEqual(expectedEdgeId);
            AssertThat(hit.Position.IsEqualApprox(new Vector3(0f, 0.5f, 0.575f)))
                .IsTrue();
            AssertThat(hit.Normal).IsEqual(Vector3.Back);
            AssertThat(Mathf.IsEqualApprox(hit.Distance, 1.425f)).IsTrue();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksFaceWithRayTriangleIntersection()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = document.AddMesh(
            mesh,
            new Transform3D(Basis.Identity, new Vector3(2f, 0f, 0f))
        );
        DocumentSceneSynchronizer synchronizer = new(world, document);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            ComponentHitResult? result = synchronizer.Picking.PickComponent(
                new Ray(new Vector3(2f, 0f, 2f), new Vector3(0f, 0f, -3f)),
                SelectionMode.Face
            );

            AssertThat(result.HasValue).IsTrue();
            ComponentHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.ComponentId).IsEqual(3UL);
            AssertThat(hit.Position).IsEqual(new Vector3(2f, 0f, 0.5f));
            AssertThat(hit.Normal).IsEqual(Vector3.Back);
            AssertThat(hit.Distance).IsEqual(1.5f);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ComponentPickingTracksGeometryAndTransformChanges()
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
        Ray originalRay = new(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward);
        Ray movedRay = new(new Vector3(4.5f, 0.5f, 2f), Vector3.Forward);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            AssertThat(synchronizer.Picking.PickVertex(originalRay).HasValue).IsTrue();

            document.SetMeshTransform(
                meshId,
                new Transform3D(Basis.Identity, new Vector3(4f, 0f, 0f))
            );
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(synchronizer.Picking.PickVertex(originalRay).HasValue).IsFalse();
            AssertThat(synchronizer.Picking.PickVertex(movedRay)?.MeshId).IsEqual(meshId);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksVertexJustOutsideMeshSilhouette()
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

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray ray = new(new Vector3(0.55f, 0.5f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsFalse();

            ComponentHitResult? result = synchronizer.Picking.PickVertex(ray);

            AssertThat(result.HasValue).IsTrue();
            AssertThat(result.GetValueOrDefault().MeshId).IsEqual(meshId);
            AssertThat(result.GetValueOrDefault().ComponentId).IsEqual(6UL);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksEdgeJustOutsideMeshSilhouette()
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
        ulong expectedEdgeId = FindEdge(mesh, 5UL, 6UL).Id;

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray ray = new(new Vector3(0.55f, 0f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsFalse();

            ComponentHitResult? result = synchronizer.Picking.PickEdge(ray);

            AssertThat(result.HasValue).IsTrue();
            AssertThat(result.GetValueOrDefault().MeshId).IsEqual(meshId);
            AssertThat(result.GetValueOrDefault().ComponentId).IsEqual(expectedEdgeId);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ForegroundMeshBlocksComponentsOnMeshesBehindIt()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh foreground = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(4f, 4f, 0.2f))
        );
        using HalfEdgeMesh background = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid foregroundId = document.AddMesh(foreground, Transform3D.Identity);
        document.AddMesh(
            background,
            new Transform3D(Basis.Identity, new Vector3(0f, 0f, -2f))
        );
        DocumentSceneSynchronizer synchronizer = new(world, document);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray ray = new(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray)?.MeshId)
                .IsEqual(foregroundId);
            AssertThat(synchronizer.Picking.PickVertex(ray).HasValue).IsFalse();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task ComponentPickingOnlySearchesContactedFace()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = new();
        VertexID first = mesh.AddVertex(new Vector3(-2f, -2f, 0f));
        VertexID second = mesh.AddVertex(new Vector3(2f, -2f, 0f));
        VertexID third = mesh.AddVertex(new Vector3(0f, 2f, 0f));
        mesh.AddFace(new VertexID[] { first, second, third });
        mesh.AddVertex(new Vector3(0.05f, 0f, 0f));
        document.AddMesh(mesh, Transform3D.Identity);
        DocumentSceneSynchronizer synchronizer = new(world, document);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray ray = new(new Vector3(0f, 0f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsTrue();
            AssertThat(synchronizer.Picking.PickVertex(ray).HasValue).IsFalse();
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    private static MeshEdge FindEdge(HalfEdgeMesh mesh, ulong firstId, ulong secondId)
    {
        foreach (MeshEdge edge in mesh.Edges())
        {
            (VertexID first, VertexID second) = mesh.GetVertices(edge);
            if (
                (first.Value == firstId && second.Value == secondId)
                || (first.Value == secondId && second.Value == firstId)
            )
            {
                return edge;
            }
        }

        throw new InvalidOperationException("Expected edge was not found.");
    }
}
