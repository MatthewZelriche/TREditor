using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using TREditor.Mesh.Storage;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed unsafe class HalfEdgeMeshSerializationTest
{
    private const int HeaderSize = 24;
    private const int VertexRecordSize = 16;

    private static readonly FieldInfo VerticesField = GetMapField("_vertices");
    private static readonly FieldInfo HalfEdgesField = GetMapField("_halfEdges");

    [TestCase]
    public void RoundTripPreservesTopologyAndAttributes()
    {
        using MeshFixture fixture = new();
        byte[] bytes = fixture.Mesh.Serialize();
        using HalfEdgeMesh restored = HalfEdgeMesh.Deserialize(bytes);

        AssertThat(restored.Serialize().AsSpan().SequenceEqual(bytes)).IsTrue();
        foreach (VertexID vertex in fixture.Vertices)
        {
            Vertex* original = GetVertices(fixture.Mesh).Get(vertex);
            Vertex* copy = GetVertices(restored).Get(vertex);
            AssertThat(copy is not null).IsTrue();
            AssertThat(copy->Position).IsEqual(original->Position);
            AssertThat(Count(restored.HalfEdges(vertex)))
                .IsEqual(Count(fixture.Mesh.HalfEdges(vertex)));
        }
        foreach (FaceID face in fixture.Faces)
        {
            List<HalfEdgeID> originalEdges = Collect(fixture.Mesh.HalfEdges(face));
            List<HalfEdgeID> restoredEdges = Collect(restored.HalfEdges(face));
            AssertThat(restoredEdges.Count).IsEqual(originalEdges.Count);
            for (int index = 0; index < originalEdges.Count; index++)
            {
                AssertThat(restoredEdges[index] == originalEdges[index]).IsTrue();
                HalfEdge* original = GetHalfEdges(fixture.Mesh).Get(originalEdges[index]);
                HalfEdge* copy = GetHalfEdges(restored).Get(restoredEdges[index]);
                AssertThat(copy->UV).IsEqual(original->UV);
            }
        }
    }

    [TestCase]
    public void EmptyMeshRoundTrips()
    {
        using HalfEdgeMesh empty = new();
        byte[] bytes = empty.Serialize();
        using HalfEdgeMesh restored = HalfEdgeMesh.Deserialize(bytes);

        AssertThat(bytes.Length).IsEqual(HeaderSize + 4);
        AssertThat(restored.Serialize().AsSpan().SequenceEqual(bytes)).IsTrue();
    }

    [TestCase]
    public void SparseHandlesAreCompactedOnSerialize()
    {
        using HalfEdgeMesh mesh = new();
        VertexID removed = mesh.AddVertex(new Vector3(9f, 9f, 9f));
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        FaceID face = mesh.AddFace(new VertexID[] { a, b, c });
        AssertThat(GetVertices(mesh).Remove(removed)).IsTrue();

        using HalfEdgeMesh restored = HalfEdgeMesh.Deserialize(mesh.Serialize());
        SlotMap<VertexMapTag, Vertex> vertices = GetVertices(restored);

        AssertThat(vertices.Count).IsEqual(3);
        AssertThat(vertices.SlotCount).IsEqual(3);
        AssertThat(Count(restored.HalfEdges(face))).IsEqual(3);
        HashSet<Vector3> positions = [];
        foreach (Vertex vertex in vertices.AsReadOnlySpan())
        {
            positions.Add(vertex.Position);
            AssertThat(Count(restored.HalfEdges(FindVertex(restored, vertex.Position))))
                .IsEqual(2);
        }
        AssertThat(positions.SetEquals([Vector3.Zero, Vector3.Right, Vector3.Up])).IsTrue();
    }

    [TestCase]
    public void DeserializeRejectsDamagedData()
    {
        using MeshFixture fixture = new();
        byte[] valid = fixture.Mesh.Serialize();

        AssertThat(Rejects(valid[..^1])).IsTrue();
        AssertThat(Rejects(valid[..(HeaderSize - 1)])).IsTrue();
        AssertThat(Rejects([.. valid, 0])).IsTrue();

        byte[] badMagic = (byte[])valid.Clone();
        badMagic[0] ^= 1;
        AssertThat(Rejects(badMagic)).IsTrue();

        byte[] badChecksum = (byte[])valid.Clone();
        badChecksum[HeaderSize + 5] ^= 1;
        AssertThat(Rejects(badChecksum)).IsTrue();

        byte[] badVersion = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(badVersion.AsSpan(8), 1);
        RewriteChecksum(badVersion);
        AssertThat(Rejects(badVersion)).IsTrue();

        byte[] danglingHandle = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(danglingHandle.AsSpan(HeaderSize), 0xfffffffe);
        RewriteChecksum(danglingHandle);
        AssertThat(Rejects(danglingHandle)).IsTrue();

        byte[] nonFinite = (byte[])valid.Clone();
        BinaryPrimitives.WriteSingleLittleEndian(nonFinite.AsSpan(HeaderSize + 4), float.NaN);
        RewriteChecksum(nonFinite);
        AssertThat(Rejects(nonFinite)).IsTrue();
    }

    [TestCase]
    public void DeserializeRejectsInvalidTopologyWithValidChecksum()
    {
        using MeshFixture fixture = new();
        byte[] damaged = fixture.Mesh.Serialize();
        // Point the first half-edge's twin at itself.
        int firstTwinOffset = HeaderSize + (fixture.Vertices.Length * VertexRecordSize) + 4;
        BinaryPrimitives.WriteUInt32LittleEndian(damaged.AsSpan(firstTwinOffset), 0);
        RewriteChecksum(damaged);

        AssertThat(Rejects(damaged)).IsTrue();
    }

    [TestCase]
    public void CannotSerializeWhileRecording()
    {
        using HalfEdgeMesh mesh = new();
        using MeshRecording recording = mesh.BeginRecording();

        AssertThat(Throws<InvalidOperationException>(() => mesh.Serialize())).IsTrue();
        recording.Rollback();
    }

    [TestCase]
    public void CannotSerializeNonFinitePositions()
    {
        using HalfEdgeMesh mesh = new();
        mesh.AddVertex(new Vector3(float.NaN, 0f, 0f));

        AssertThat(Throws<InvalidOperationException>(() => mesh.Serialize())).IsTrue();
    }

    private static bool Rejects(byte[] data)
    {
        return Throws<InvalidDataException>(() => HalfEdgeMesh.Deserialize(data).Dispose());
    }

    private static void RewriteChecksum(byte[] data)
    {
        uint crc = 0xffffffffu;
        foreach (byte value in data.AsSpan(0, data.Length - 4))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                uint mask = 0u - (crc & 1u);
                crc = (crc >> 1) ^ (0xedb88320u & mask);
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 4), ~crc);
    }

    private static VertexID FindVertex(HalfEdgeMesh mesh, Vector3 position)
    {
        SlotMap<VertexMapTag, Vertex> vertices = GetVertices(mesh);
        ReadOnlySpan<Vertex> rows = vertices.AsReadOnlySpan();
        for (int index = 0; index < rows.Length; index++)
        {
            if (rows[index].Position == position)
            {
                return vertices.HandleAt(index);
            }
        }
        return default;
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

    private static SlotMap<HalfEdgeMapTag, HalfEdge> GetHalfEdges(HalfEdgeMesh mesh)
    {
        return (SlotMap<HalfEdgeMapTag, HalfEdge>)HalfEdgesField.GetValue(mesh)!;
    }

    private static FieldInfo GetMapField(string name)
    {
        return typeof(HalfEdgeMesh).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }

    private sealed class MeshFixture : IDisposable
    {
        public HalfEdgeMesh Mesh { get; } = new();
        public VertexID[] Vertices { get; }
        public FaceID[] Faces { get; }

        public MeshFixture()
        {
            Vertices =
            [
                Mesh.AddVertex(new Vector3(0.25f, 0.5f, 0.75f)),
                Mesh.AddVertex(new Vector3(1f, 0f, 0f)),
                Mesh.AddVertex(new Vector3(0f, 1f, 0f)),
                Mesh.AddVertex(new Vector3(1f, 1f, 0f)),
            ];
            Faces =
            [
                Mesh.AddFace(
                    [Vertices[0], Vertices[1], Vertices[2]],
                    [new Vector2(0.1f, 0.2f), new Vector2(0.3f, 0.4f), new Vector2(0.5f, 0.6f)]
                ),
                Mesh.AddFace(
                    [Vertices[1], Vertices[0], Vertices[3]],
                    [new Vector2(0.7f, 0.8f), new Vector2(0.9f, 1f), new Vector2(0.2f, 0.4f)]
                ),
            ];
            foreach (FaceID face in Faces)
            {
                AssertThat(face.IsValid).IsTrue();
            }
        }

        public void Dispose()
        {
            Mesh.Dispose();
        }
    }
}
