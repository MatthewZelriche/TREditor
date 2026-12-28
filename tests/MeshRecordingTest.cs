using System;
using System.Collections.Generic;
using System.Reflection;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using TREditor.Mesh.Storage;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed unsafe class MeshRecordingTest
{
    private static readonly FieldInfo VerticesField = GetMapField("_vertices");

    [TestCase]
    public void CommitRevertsAndReplaysIdenticalTopologyHandles()
    {
        using HalfEdgeMesh mesh = new();

        using MeshRecording recording = mesh.BeginRecording();
        Triangle original = AddTriangle(mesh);
        List<HalfEdgeID> originalEdges = Collect(mesh.HalfEdges(original.Face));
        MeshPatch patch = recording.Commit();

        AssertThat(original.Face.IsValid).IsTrue();
        AssertThat(patch.ByteSize > 0).IsTrue();

        mesh.Revert(patch);
        AssertThat(GetVertices(mesh).Get(original.A) == null).IsTrue();
        AssertThat(Count(mesh.HalfEdges(original.Face))).IsEqual(0);

        using MeshRecording replayRecording = mesh.BeginRecording();
        Triangle replayed = AddTriangle(mesh);
        List<HalfEdgeID> replayedEdges = Collect(mesh.HalfEdges(replayed.Face));
        replayRecording.Commit();

        AssertThat(replayed.A == original.A).IsTrue();
        AssertThat(replayed.B == original.B).IsTrue();
        AssertThat(replayed.C == original.C).IsTrue();
        AssertThat(replayed.Face == original.Face).IsTrue();
        AssertSameHandles(replayedEdges, originalEdges);
    }

    [TestCase]
    public void DisposeRollsBackTopologyAndAttributes()
    {
        using HalfEdgeMesh mesh = new();
        VertexID retained = mesh.AddVertex(new Vector3(1f, 2f, 3f));
        VertexID temporary;

        using (mesh.BeginRecording())
        {
            GetVertices(mesh).GetMutable(retained)->Position = new Vector3(4f, 5f, 6f);
            temporary = mesh.AddVertex(new Vector3(7f, 8f, 9f));
        }

        AssertThat(GetVertices(mesh).Get(retained)->Position).IsEqual(new Vector3(1f, 2f, 3f));
        AssertThat(GetVertices(mesh).Get(temporary) == null).IsTrue();
    }

    [TestCase]
    public void CommittedAttributeMutationIsRestoredByPatch()
    {
        using HalfEdgeMesh mesh = new();
        VertexID vertex = mesh.AddVertex(new Vector3(1f, 2f, 3f));

        using MeshRecording recording = mesh.BeginRecording();
        GetVertices(mesh).GetMutable(vertex)->Position = new Vector3(4f, 5f, 6f);
        MeshPatch patch = recording.Commit();

        AssertThat(GetVertices(mesh).Get(vertex)->Position).IsEqual(new Vector3(4f, 5f, 6f));
        AssertThat(patch.ByteSize > 0).IsTrue();

        mesh.Revert(patch);
        AssertThat(GetVertices(mesh).Get(vertex)->Position).IsEqual(new Vector3(1f, 2f, 3f));
    }

    [TestCase]
    public void FaceMaterialEditsRollBackAndCopiesKeepTheirAssignments()
    {
        using HalfEdgeMesh mesh = new();
        Triangle triangle = AddTriangle(mesh);
        AssertThat(mesh.GetFaceMaterialId(triangle.Face) == 0).IsTrue();

        using (mesh.BeginRecording())
        {
            mesh.SetFaceMaterialId(triangle.Face, 1);
        }
        AssertThat(mesh.GetFaceMaterialId(triangle.Face) == 0).IsTrue();

        using MeshRecording recording = mesh.BeginRecording();
        mesh.SetFaceMaterialId(triangle.Face, 2);
        MeshPatch patch = recording.Commit();
        using HalfEdgeMesh copy = mesh.Copy();
        mesh.Revert(patch);
        AssertThat(mesh.GetFaceMaterialId(triangle.Face) == 0).IsTrue();
        AssertThat(copy.GetFaceMaterialId(triangle.Face) == 2).IsTrue();
    }

    [TestCase]
    public void RevertRestoresTopologyChangedByAdjacentFace()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(1f, 1f, 0f));
        FaceID basis = mesh.AddFace(new VertexID[] { a, b, c });

        using MeshRecording recording = mesh.BeginRecording();
        FaceID adjacent = mesh.AddFace(new VertexID[] { b, a, d });
        List<HalfEdgeID> originalEdges = Collect(mesh.HalfEdges(adjacent));
        MeshPatch patch = recording.Commit();

        mesh.Revert(patch);
        AssertThat(Count(mesh.HalfEdges(adjacent))).IsEqual(0);
        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(b))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(d))).IsEqual(0);
        AssertThat(Count(mesh.HalfEdges(basis))).IsEqual(3);

        using MeshRecording replayRecording = mesh.BeginRecording();
        FaceID replayed = mesh.AddFace(new VertexID[] { b, a, d });
        List<HalfEdgeID> replayedEdges = Collect(mesh.HalfEdges(replayed));
        replayRecording.Commit();

        AssertThat(replayed == adjacent).IsTrue();
        AssertSameHandles(replayedEdges, originalEdges);
    }

    [TestCase]
    public void NestedRecordingIsRejected()
    {
        using HalfEdgeMesh mesh = new();
        using MeshRecording recording = mesh.BeginRecording();

        AssertThat(Throws<InvalidOperationException>(() => mesh.BeginRecording())).IsTrue();

        recording.Rollback();
        AssertThat(recording.IsActive).IsFalse();
    }

    [TestCase]
    public void StalePatchesAreRejectedUntilNewerStateIsReverted()
    {
        using HalfEdgeMesh mesh = new();

        using MeshRecording firstRecording = mesh.BeginRecording();
        VertexID first = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        MeshPatch firstPatch = firstRecording.Commit();

        using MeshRecording secondRecording = mesh.BeginRecording();
        mesh.AddVertex(new Vector3(2f, 0f, 0f));
        MeshPatch secondPatch = secondRecording.Commit();

        AssertThat(Throws<InvalidOperationException>(() => mesh.Revert(firstPatch))).IsTrue();

        mesh.Revert(secondPatch);
        mesh.Revert(firstPatch);
        AssertThat(GetVertices(mesh).Get(first) == null).IsTrue();
        AssertThat(Throws<InvalidOperationException>(() => mesh.Revert(firstPatch))).IsTrue();
    }

    [TestCase]
    public void PatchFromAnotherMeshIsRejected()
    {
        using HalfEdgeMesh first = new();
        using HalfEdgeMesh second = new();
        using MeshRecording recording = first.BeginRecording();
        first.AddVertex(Vector3.Zero);
        MeshPatch patch = recording.Commit();

        AssertThat(Throws<InvalidOperationException>(() => second.Revert(patch))).IsTrue();
    }

    [TestCase]
    public void EmptyPatchCanOnlyBeRevertedOnce()
    {
        using HalfEdgeMesh mesh = new();
        using MeshRecording recording = mesh.BeginRecording();
        MeshPatch patch = recording.Commit();

        AssertThat(patch.ByteSize).IsEqual(0);
        AssertThat(recording.IsActive).IsFalse();

        mesh.Revert(patch);
        AssertThat(Throws<InvalidOperationException>(() => mesh.Revert(patch))).IsTrue();
        AssertThat(Throws<InvalidOperationException>(() => recording.Commit())).IsTrue();
        recording.Rollback();
    }

    private static Triangle AddTriangle(HalfEdgeMesh mesh)
    {
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        FaceID face = mesh.AddFace(new VertexID[] { a, b, c });
        return new Triangle(a, b, c, face);
    }

    private static int Count(HalfEdgeMesh.HalfEdgesAroundVertexView view)
    {
        int count = 0;
        foreach (HalfEdgeID _ in view)
        {
            count++;
        }
        return count;
    }

    private static int Count(HalfEdgeMesh.HalfEdgesAroundFaceView view)
    {
        int count = 0;
        foreach (HalfEdgeID _ in view)
        {
            count++;
        }
        return count;
    }

    private static List<HalfEdgeID> Collect(HalfEdgeMesh.HalfEdgesAroundFaceView view)
    {
        List<HalfEdgeID> result = [];
        foreach (HalfEdgeID halfEdge in view)
        {
            result.Add(halfEdge);
        }
        return result;
    }

    private static void AssertSameHandles(List<HalfEdgeID> actual, List<HalfEdgeID> expected)
    {
        AssertThat(actual.Count).IsEqual(expected.Count);
        for (int index = 0; index < actual.Count; index++)
        {
            AssertThat(actual[index] == expected[index]).IsTrue();
        }
    }

    private static bool Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    private static SlotMap<VertexMapTag, Vertex> GetVertices(HalfEdgeMesh mesh)
    {
        return (SlotMap<VertexMapTag, Vertex>)VerticesField.GetValue(mesh)!;
    }

    private static FieldInfo GetMapField(string name)
    {
        return typeof(HalfEdgeMesh).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }

    private readonly record struct Triangle(VertexID A, VertexID B, VertexID C, FaceID Face);
}
