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
    public async Task PicksVertexAtProjectedScreenPosition()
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
                CreatePickQuery(
                    world,
                    new Ray(new Vector3(0.5f, 0.5f, 2f), Vector3.Forward)
                )
            );

            AssertThat(result.HasValue).IsTrue();
            ComponentHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.ComponentId).IsEqual(6UL);
            AssertThat(hit.Position.IsEqualApprox(new Vector3(0.5f, 0.5f, 0.5f)))
                .IsTrue();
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
    public async Task PicksSilhouetteVertexFromDistantCamera()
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
            Vector3 origin = new(11.999924f, 8.82867f, 10.075927f);
            Vector3 direction = new Vector3(0.55f, 0.55f, 0.55f) - origin;

            ComponentHitResult? result = synchronizer.Picking.PickVertex(
                CreatePickQuery(world, new Ray(origin, direction))
            );

            AssertThat(result?.MeshId).IsEqual(meshId);
            AssertThat(result?.ComponentId).IsEqual(6UL);
        }
        finally
        {
            synchronizer.Dispose();
            world.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task PicksEdgeAtProjectedScreenPosition()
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
                CreatePickQuery(
                    world,
                    new Ray(new Vector3(0f, 0.5f, 2f), Vector3.Forward)
                )
            );

            AssertThat(result.HasValue).IsTrue();
            ComponentHitResult hit = result.GetValueOrDefault();
            AssertThat(hit.MeshId).IsEqual(meshId);
            AssertThat(hit.ComponentId).IsEqual(expectedEdgeId);
            AssertThat(hit.Position.IsEqualApprox(new Vector3(0f, 0.5f, 0.5f)))
                .IsTrue();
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
                CreatePickQuery(
                    world,
                    new Ray(
                        new Vector3(2f, 0f, 2f),
                        new Vector3(0f, 0f, -3f)
                    )
                ),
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
            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, originalRay)).HasValue
                )
                .IsTrue();

            document.SetMeshTransform(
                meshId,
                new Transform3D(Basis.Identity, new Vector3(4f, 0f, 0f))
            );
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, originalRay)).HasValue
                )
                .IsFalse();
            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, movedRay))?.MeshId
                )
                .IsEqual(meshId);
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
            Ray ray = new(new Vector3(0.51f, 0.5f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsFalse();

            ComponentHitResult? result = synchronizer.Picking.PickVertex(
                CreatePickQuery(world, ray)
            );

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
            Ray ray = new(new Vector3(0.505f, 0f, 2f), Vector3.Forward);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsFalse();

            ComponentHitResult? result = synchronizer.Picking.PickEdge(
                CreatePickQuery(world, ray)
            );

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
    public async Task PicksEdgeAtShallowMeshCorner()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(10.152672f, 10f, 8.359456f))
        );
        document.AddMesh(
            mesh,
            new Transform3D(
                Basis.Identity,
                new Vector3(4.9067593f, -0.1772423f, -4.183616f)
            )
        );
        DocumentSceneSynchronizer synchronizer = new(world, document);
        Ray ray = new(
            new Vector3(4.4472904f, 5.587512f, 2.1955714f),
            new Vector3(0.010684177f, -0.32607186f, -0.9452846f)
        );

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(synchronizer.Picking.PickObject(ray).HasValue).IsTrue();
            AssertThat(
                    synchronizer.Picking.PickEdge(CreatePickQuery(world, ray)).HasValue
                )
                .IsTrue();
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
            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, ray)).HasValue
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
            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, ray)).HasValue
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
    public async Task VertexAndEdgePickingReturnNullWhenApertureMisses()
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

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            Ray ray = new(new Vector3(10f, 10f, 2f), Vector3.Forward);

            AssertThat(
                    synchronizer.Picking.PickVertex(CreatePickQuery(world, ray)).HasValue
                )
                .IsFalse();
            AssertThat(
                    synchronizer.Picking.PickEdge(CreatePickQuery(world, ray)).HasValue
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
    public async Task VertexToleranceRemainsSixPixelsAtDifferentDistances()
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
        Vector3 vertex = new(0.5f, 0.5f, 0.5f);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(
                    synchronizer
                        .Picking.PickVertex(
                            CreatePickQuery(
                                world,
                                new Vector3(0.5f, 0.5f, 2f),
                                vertex,
                                new Vector2(5.5f, 0f)
                            )
                        )
                        .HasValue
                )
                .IsTrue();
            AssertThat(
                    synchronizer
                        .Picking.PickVertex(
                            CreatePickQuery(
                                world,
                                new Vector3(0.5f, 0.5f, 20f),
                                vertex,
                                new Vector2(5.5f, 0f)
                            )
                        )
                        .HasValue
                )
                .IsTrue();
            AssertThat(
                    synchronizer
                        .Picking.PickVertex(
                            CreatePickQuery(
                                world,
                                new Vector3(0.5f, 0.5f, 2f),
                                vertex,
                                new Vector2(6.5f, 0f)
                            )
                        )
                        .HasValue
                )
                .IsFalse();
            AssertThat(
                    synchronizer
                        .Picking.PickVertex(
                            CreatePickQuery(
                                world,
                                new Vector3(0.5f, 0.5f, 20f),
                                vertex,
                                new Vector2(6.5f, 0f)
                            )
                        )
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
    public async Task EdgeToleranceUsesPixelsWithOrthographicCamera()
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
        Vector3 edgeCenter = new(0f, 0.5f, 0.5f);

        try
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            AssertThat(
                    synchronizer
                        .Picking.PickEdge(
                            CreatePickQuery(
                                world,
                                new Vector3(0f, 0.5f, 2f),
                                edgeCenter,
                                new Vector2(0f, -2.25f),
                                Camera3D.ProjectionType.Orthogonal
                            )
                        )
                        .HasValue
                )
                .IsTrue();
            AssertThat(
                    synchronizer
                        .Picking.PickEdge(
                            CreatePickQuery(
                                world,
                                new Vector3(0f, 0.5f, 2f),
                                edgeCenter,
                                new Vector2(0f, -2.75f),
                                Camera3D.ProjectionType.Orthogonal
                            )
                        )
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
    public async Task PicksLooseComponentsAfterDeletingTheirFace()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Node3D world = new();
        tree.Root.AddChild(world);
        Document document = new();
        using HalfEdgeMesh mesh = new();
        VertexID first = mesh.AddVertex(Vector3.Left);
        VertexID second = mesh.AddVertex(Vector3.Right);
        FaceID face = mesh.AddFace([first, second, mesh.AddVertex(Vector3.Up)]);
        ulong edgeId = FindEdge(mesh, first.Value, second.Value).Id;
        Guid meshId = document.AddMesh(mesh, Transform3D.Identity);
        DocumentSceneSynchronizer synchronizer = new(world, document);
        try
        {
            Session session = new(document);
            session.Selection.Apply(new SelectionState.Snapshot(
                SelectionMode.Face, new MeshSelectionGroup[] { new(meshId, [face.Value]) }
            ));
            session.Commands.Execute(new DeleteSelectionCommand(document, session.Selection));
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            Ray edgeRay = new(new Vector3(0f, 0f, 2f), Vector3.Forward);
            Ray vertexRay = new(new Vector3(-1f, 0f, 2f), Vector3.Forward);
            AssertThat(synchronizer.Picking.PickFace(edgeRay).HasValue).IsFalse();
            AssertThat(synchronizer.Picking.PickEdge(CreatePickQuery(world, edgeRay))?.ComponentId)
                .IsEqual(edgeId);
            AssertThat(synchronizer.Picking.PickVertex(CreatePickQuery(world, vertexRay))?.ComponentId)
                .IsEqual(first.Value);
            AssertThat(session.Selection.IsEmpty).IsTrue();

            AssertThat(session.Commands.Undo()).IsTrue();
            AssertThat(mesh.FaceCount).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].ComponentIds[0]).IsEqual(face.Value);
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

    private static ComponentPickQuery CreatePickQuery(Node3D world, Ray ray)
    {
        Camera3D? camera = world.GetNodeOrNull<Camera3D>("ComponentPickCamera");
        if (camera is null)
        {
            camera = new Camera3D { Name = "ComponentPickCamera" };
            world.AddChild(camera);
        }

        Vector3 direction = ray.Direction.Normalized();
        Vector3 up = Mathf.Abs(direction.Dot(Vector3.Up)) > 0.99f
            ? Vector3.Right
            : Vector3.Up;
        camera.GlobalPosition = ray.Origin;
        camera.LookAt(ray.Origin + direction, up);
        Vector2 screenPosition = camera.GetViewport().GetVisibleRect().Size / 2f;
        return new ComponentPickQuery(ray, camera, screenPosition);
    }

    private static ComponentPickQuery CreatePickQuery(
        Node3D world,
        Vector3 cameraPosition,
        Vector3 target,
        Vector2 screenOffset,
        Camera3D.ProjectionType projection = Camera3D.ProjectionType.Perspective
    )
    {
        Camera3D? camera = world.GetNodeOrNull<Camera3D>("ComponentPickCamera");
        if (camera is null)
        {
            camera = new Camera3D { Name = "ComponentPickCamera" };
            world.AddChild(camera);
        }

        camera.Projection = projection;
        camera.Size = 4f;
        camera.GlobalPosition = cameraPosition;
        camera.LookAt(target);
        Vector2 screenPosition = camera.UnprojectPosition(target) + screenOffset;
        Ray ray = new(
            camera.ProjectRayOrigin(screenPosition),
            camera.ProjectRayNormal(screenPosition)
        );
        return new ComponentPickQuery(ray, camera, screenPosition);
    }
}
