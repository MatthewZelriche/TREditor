using System;
using System.Collections.Generic;
using Godot;
using GdUnit4;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class SelectionTransformBehaviorTest
{
    [TestCase]
    [RequireGodotRuntime]
    public void ComponentsOnlySupportTranslation()
    {
        Node3D root = new();
        PickingService picking = new(root);
        Session session = new(new Document());
        SelectionTransformBehavior[] behaviors =
        [
            new VertexTransformBehavior(
                session.Document,
                session.Commands,
                session.Selection,
                picking,
                null
            ),
            new EdgeTransformBehavior(
                session.Document,
                session.Commands,
                session.Selection,
                picking,
                null
            ),
            new FaceTransformBehavior(
                session.Document,
                session.Commands,
                session.Selection,
                picking,
                null
            ),
        ];

        try
        {
            foreach (SelectionTransformBehavior behavior in behaviors)
            {
                AssertThat(behavior.Supports(TransformMode.Translate)).IsTrue();
                AssertThat(behavior.Supports(TransformMode.Rotate)).IsFalse();
                AssertThat(behavior.Supports(TransformMode.Scale)).IsFalse();
            }
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void FacePivotUsesSelectedBoundaryVertices()
    {
        Node3D root = new();
        PickingService picking = new(root);
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Transform3D transform = new(Basis.Identity, new Vector3(4f, 2f, -3f));
        Guid meshId = session.Document.AddMesh(mesh, transform);
        FaceID face = new(3);
        session.Commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Face,
                new[] { new MeshSelectionGroup(meshId, new[] { face.Value }) }
            )
        );
        FaceTransformBehavior behavior = new(
            session.Document,
            session.Commands,
            session.Selection,
            picking,
            null
        );

        try
        {
            Vector3 expected = Vector3.Zero;
            int count = 0;
            foreach (HalfEdgeID halfEdge in mesh.HalfEdges(face))
            {
                expected += transform * mesh.GetVertexPosition(mesh.GetOrigin(halfEdge));
                count++;
            }
            expected /= count;

            AssertThat(behavior.TryGetPivot(TransformSpace.World, out Transform3D pivot)).IsTrue();
            AssertThat(pivot.Basis.IsEqualApprox(Basis.Identity)).IsTrue();
            AssertThat(pivot.Origin.IsEqualApprox(expected)).IsTrue();
            AssertThat(pivot.Origin.IsEqualApprox(transform * mesh.GetVertexCentroid())).IsFalse();
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LocalFacePivotUsesOutwardNormalUnderRotationScaleAndReflection()
    {
        using HalfEdgeMesh mesh = new();
        FaceID face = mesh.AddFace(
            [mesh.AddVertex(Vector3.Zero), mesh.AddVertex(new(1, 0, 1)), mesh.AddVertex(new(0, 1, 1))]
        );
        Basis rotation = new(Vector3.Up, 0.4f);
        Basis basis = rotation * Basis.FromScale(new Vector3(-2f, 3f, 0.5f));
        Session session = new(new Document());
        Guid meshId = session.Document.AddMesh(mesh, new Transform3D(basis, Vector3.One));
        session.Commands.Execute(new SelectionChangedCommand(
            session.Selection, SelectionMode.Face, [new MeshSelectionGroup(meshId, [face.Value])]
        ));

        Node3D root = new();
        PickingService picking = new(root);
        try
        {
            FaceTransformBehavior behavior = new(
                session.Document, session.Commands, session.Selection, picking, null
            );
            AssertThat(behavior.TryGetPivot(TransformSpace.Local, out Transform3D pivot)).IsTrue();
            Vector3 expected = rotation * new Vector3(0.5f, -1f / 3f, 2f).Normalized();
            AssertThat(pivot.Basis.Y.IsEqualApprox(expected)).IsTrue();
            AssertThat(pivot.Basis.X.Cross(pivot.Basis.Y).IsEqualApprox(pivot.Basis.Z)).IsTrue();
            AssertThat(Mathf.IsZeroApprox(pivot.Basis.X.Dot(expected))).IsTrue();
            AssertThat(Mathf.IsZeroApprox(pivot.Basis.Z.Dot(expected))).IsTrue();
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LocalFacePivotAveragesDirectionsAndUsesFirstNormalWhenTheyCancel()
    {
        using HalfEdgeMesh mesh = new();
        FaceID face = mesh.AddFace(
            [mesh.AddVertex(Vector3.Zero), mesh.AddVertex(Vector3.Right), mesh.AddVertex(Vector3.Up)]
        );
        Session session = new(new Document());
        Guid first = session.Document.AddMesh(mesh, Transform3D.Identity);
        Basis basis = new Basis(Vector3.Right, Mathf.Pi / 2f) * Basis.FromScale(new(2, 1, 1));
        Guid second = session.Document.AddMesh(mesh, new Transform3D(basis, Vector3.Zero));
        session.Commands.Execute(new SelectionChangedCommand(
            session.Selection,
            SelectionMode.Face,
            [new MeshSelectionGroup(first, [face.Value]), new MeshSelectionGroup(second, [face.Value])]
        ));

        Node3D root = new();
        PickingService picking = new(root);
        try
        {
            FaceTransformBehavior behavior = new(
                session.Document, session.Commands, session.Selection, picking, null
            );
            AssertThat(behavior.TryGetPivot(TransformSpace.Local, out Transform3D pivot)).IsTrue();
            AssertThat(pivot.Basis.Y.IsEqualApprox((Vector3.Back - Vector3.Up).Normalized()))
                .IsTrue();

            session.Document.SetMeshTransform(
                second, new Transform3D(new Basis(Vector3.Right, Mathf.Pi), Vector3.Zero)
            );
            AssertThat(behavior.TryGetPivot(TransformSpace.Local, out pivot)).IsTrue();
            AssertThat(pivot.Basis.Y.IsEqualApprox(Vector3.Back)).IsTrue();
            AssertThat(pivot.Basis.Z.IsEqualApprox(Vector3.Up)).IsTrue();
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void FaceTranslationMovesUniqueVerticesAndSupportsUndoRedo()
    {
        Node3D root = new();
        PickingService picking = new(root);
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        FaceID firstFace = new(3);
        FaceID secondFace = new(4);
        session.Commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Face,
                new[]
                {
                    new MeshSelectionGroup(
                        meshId,
                        new[] { firstFace.Value, secondFace.Value }
                    ),
                }
            )
        );
        FaceTransformBehavior behavior = new(
            session.Document,
            session.Commands,
            session.Selection,
            picking,
            null
        );
        Dictionary<VertexID, Vector3> before = [];
        HashSet<VertexID> selected = [];
        for (ulong index = 0; index < 8; index++)
        {
            VertexID vertex = new(index);
            before.Add(vertex, mesh.GetVertexPosition(vertex));
        }
        foreach (FaceID face in new[] { firstFace, secondFace })
        {
            foreach (HalfEdgeID halfEdge in mesh.HalfEdges(face))
            {
                selected.Add(mesh.GetOrigin(halfEdge));
            }
        }
        Vector3 translation = new(1.5f, -2f, 0.25f);

        try
        {
            AssertThat(behavior.TryGetPivot(TransformSpace.Local, out Transform3D pivot)).IsTrue();
            behavior.BeginTransform(pivot, TransformSpace.Local);
            behavior.UpdateTransform(pivot.Translated(translation));
            behavior.EndTransform();

            foreach ((VertexID vertex, Vector3 position) in before)
            {
                Vector3 expected = selected.Contains(vertex)
                    ? position + translation
                    : position;
                AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(expected)).IsTrue();
            }
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Translate Components");

            AssertThat(session.Commands.Undo()).IsTrue();
            foreach ((VertexID vertex, Vector3 position) in before)
            {
                AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(position)).IsTrue();
            }

            AssertThat(session.Commands.Redo()).IsTrue();
            foreach ((VertexID vertex, Vector3 position) in before)
            {
                Vector3 expected = selected.Contains(vertex)
                    ? position + translation
                    : position;
                AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(expected)).IsTrue();
            }
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void CancelingComponentTranslationRestoresVertices()
    {
        Node3D root = new();
        PickingService picking = new(root);
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        VertexID vertex = new(6);
        Vector3 before = mesh.GetVertexPosition(vertex);
        session.Commands.Execute(
            new SelectionChangedCommand(
                session.Selection,
                SelectionMode.Vertex,
                new[] { new MeshSelectionGroup(meshId, new[] { vertex.Value }) }
            )
        );
        VertexTransformBehavior behavior = new(
            session.Document,
            session.Commands,
            session.Selection,
            picking,
            null
        );

        try
        {
            AssertThat(behavior.TryGetPivot(TransformSpace.World, out Transform3D pivot)).IsTrue();
            behavior.BeginTransform(pivot, TransformSpace.World);
            behavior.UpdateTransform(pivot.Translated(Vector3.One));
            behavior.CancelTransform();

            AssertThat(mesh.GetVertexPosition(vertex).IsEqualApprox(before)).IsTrue();
            AssertThat(behavior.IsTransforming).IsFalse();
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Change Selection");
        }
        finally
        {
            picking.Dispose();
            root.Free();
        }
    }
}
