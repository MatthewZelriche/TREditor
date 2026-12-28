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
public sealed unsafe class HalfEdgeMeshTest
{
    private static readonly FieldInfo VerticesField = GetMapField("_vertices");
    private static readonly FieldInfo HalfEdgesField = GetMapField("_halfEdges");
    private static readonly FieldInfo FacesField = GetMapField("_faces");

    [TestCase]
    public void ExtrudingABoundaryLoopSharesCopiesAtAdjacentEdges()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices =
        [
            mesh.AddVertex(Vector3.Zero),
            mesh.AddVertex(Vector3.Right),
            mesh.AddVertex(Vector3.Right + Vector3.Up),
            mesh.AddVertex(Vector3.Up),
        ];
        FaceID face = mesh.AddFace(vertices);
        AssertThat(face.IsValid).IsTrue();
        List<ulong> edges = [];
        foreach (HalfEdgeID halfEdge in mesh.HalfEdges(face))
        {
            edges.Add(mesh.GetEdge(halfEdge).Id);
        }
        Dictionary<VertexID, Vector3> positions = [];
        foreach (VertexID vertex in vertices)
        {
            positions.Add(vertex, mesh.GetVertexPosition(vertex) + Vector3.Back);
        }

        using MeshRecording recording = mesh.BeginRecording();
        ulong[] outer = new ulong[edges.Count];
        AssertThat(
                mesh.TryExtrudeBoundaryEdges(
                    [edges[2], edges[0], edges[3], edges[1]],
                    positions,
                    outer
                )
            )
            .IsTrue();
        AssertThat(mesh.VertexCount).IsEqual(8);
        AssertThat(mesh.EdgeCount).IsEqual(12);
        AssertThat(mesh.FaceCount).IsEqual(5);
        AssertThat(mesh.FindTopologyError()).IsNull();
        foreach (ulong edge in edges)
        {
            AssertThat(mesh.GetBoundaryHalfEdge(new HalfEdgeID(edge)).IsValid).IsFalse();
        }
        foreach (ulong edge in outer)
        {
            HalfEdgeID boundary = mesh.GetBoundaryHalfEdge(new HalfEdgeID(edge));
            AssertThat(boundary.IsValid).IsTrue();
            AssertThat(mesh.GetVertexPosition(mesh.GetOrigin(boundary)).Z).IsEqual(1f);
        }

        mesh.Revert(recording.Commit());
        AssertThat(mesh.VertexCount).IsEqual(4);
        AssertThat(mesh.FaceCount).IsEqual(1);
        AssertThat(mesh.FindTopologyError()).IsNull();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExtrudingAdjacentFacesOfAClosedMeshAddsWallsOnlyAtThePerimeter(bool hasInterior)
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        FaceID[] faces = hasInterior ? [new(0), new(1), new(2), new(4), new(5)] : [new(0), new(2)];
        Vector3 offset = hasInterior ? Vector3.Forward : new Vector3(0f, -1f, -1f);
        ulong[] faceIds = new ulong[faces.Length];
        Dictionary<VertexID, Vector3> positions = [];
        Dictionary<HalfEdgeID, Vector2> originalUVs = [];
        for (int index = 0; index < faces.Length; index++)
        {
            FaceID face = faces[index];
            faceIds[index] = face.Value;
            mesh.SetFaceMaterialId(face, (uint)(index + 1));
            foreach (HalfEdgeID edge in mesh.HalfEdges(face))
            {
                VertexID vertex = mesh.GetOrigin(edge);
                positions[vertex] = mesh.GetVertexPosition(vertex) + offset;
                originalUVs.Add(edge, GetHalfEdges(mesh).Get(edge)->UV);
            }
        }

        using MeshRecording recording = mesh.BeginRecording();
        ulong[] caps = new ulong[faces.Length];
        AssertThat(mesh.TryExtrudeFaces(faceIds, positions, caps)).IsTrue();
        AssertThat(caps.AsSpan().SequenceEqual(faceIds)).IsTrue();
        int perimeterSize = hasInterior ? 4 : 6;
        AssertThat(mesh.VertexCount).IsEqual(8 + perimeterSize);
        AssertThat(mesh.EdgeCount).IsEqual(12 + 2 * perimeterSize);
        AssertThat(mesh.FaceCount).IsEqual(6 + perimeterSize);
        AssertThat(mesh.FindTopologyError()).IsNull();
        for (int index = 0; index < faces.Length; index++)
        {
            AssertThat(mesh.GetFaceMaterialId(new FaceID(caps[index])) == (uint)(index + 1))
                .IsTrue();
        }
        foreach (ulong id in mesh.Triangulate().TriangleFaceIds)
        {
            if (!caps.AsSpan().Contains(id))
            {
                AssertThat(mesh.GetFaceMaterialId(new FaceID(id)) == 0).IsTrue();
            }
        }
        foreach (MeshEdge edge in mesh.Edges())
        {
            AssertThat(mesh.GetBoundaryHalfEdge(edge.First).IsValid).IsFalse();
        }
        foreach ((HalfEdgeID edge, Vector2 uv) in originalUVs)
        {
            AssertThat(GetHalfEdges(mesh).Get(edge)->UV).IsEqual(uv);
        }
        foreach ((VertexID vertex, Vector3 position) in positions)
        {
            Vector3 original = position - offset;
            Vector3 expected = hasInterior && original.Z < 0f ? position : original;
            AssertThat(mesh.GetVertexPosition(vertex)).IsEqual(expected);
        }
    }

    [TestCase]
    public void ExtrudingRegionsThatMeetAtAVertexKeepsTheirCapsTopologicallySeparate()
    {
        using HalfEdgeMesh mesh = new();
        VertexID center = mesh.AddVertex(Vector3.Zero);
        VertexID right = mesh.AddVertex(Vector3.Right);
        VertexID up = mesh.AddVertex(Vector3.Up);
        VertexID left = mesh.AddVertex(Vector3.Left);
        VertexID down = mesh.AddVertex(Vector3.Down);
        FaceID first = mesh.AddFace([center, right, up]);
        AssertThat(mesh.AddFace([center, up, left]).IsValid).IsTrue();
        FaceID second = mesh.AddFace([center, left, down]);
        AssertThat(mesh.AddFace([center, down, right]).IsValid).IsTrue();
        Dictionary<VertexID, Vector3> positions = [];
        foreach (VertexID vertex in new[] { center, right, up, left, down })
        {
            positions.Add(vertex, mesh.GetVertexPosition(vertex) + Vector3.Back);
        }

        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.TryExtrudeFaces([first.Value, second.Value], positions, [])).IsTrue();
        AssertThat(mesh.VertexCount).IsEqual(11);
        AssertThat(mesh.FaceCount).IsEqual(10);
        AssertThat(mesh.FindTopologyError()).IsNull();
        List<VertexID> firstCap = [];
        foreach (HalfEdgeID edge in mesh.HalfEdges(first))
        {
            firstCap.Add(mesh.GetOrigin(edge));
        }
        foreach (HalfEdgeID edge in mesh.HalfEdges(second))
        {
            AssertThat(firstCap.Contains(mesh.GetOrigin(edge))).IsFalse();
        }
    }

    [TestCase]
    public void AddVertexStoresPosition()
    {
        using HalfEdgeMesh mesh = new();
        Vector3 initial = new(1f, 2f, 3f);

        VertexID vertex = mesh.AddVertex(initial);
        Vertex* row = GetVertices(mesh).Get(vertex);

        AssertThat(vertex.IsValid).IsTrue();
        AssertThat(row is not null).IsTrue();
        AssertThat(row->Position).IsEqual(initial);
    }

    [TestCase]
    public void InvalidAndIsolatedElementsProduceEmptyViews()
    {
        using HalfEdgeMesh mesh = new();
        VertexID isolated = mesh.AddVertex(Vector3.Zero);

        AssertThat(Count(mesh.HalfEdges(isolated))).IsEqual(0);
        AssertThat(Count(mesh.HalfEdges(default(VertexID)))).IsEqual(0);
        AssertThat(Count(mesh.HalfEdges(default(FaceID)))).IsEqual(0);
    }

    [TestCase]
    public void AddFaceCreatesPairedEdgesAndPreservesCornerUVs()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID[] vertices = [a, b, c];
        Vector2[] cornerUVs =
        [
            new Vector2(0.25f, 0.25f),
            new Vector2(0.75f, 0.25f),
            new Vector2(0.25f, 0.75f),
        ];

        FaceID face = mesh.AddFace(vertices, cornerUVs);
        List<HalfEdgeID> faceEdges = Collect(mesh.HalfEdges(face));
        SlotMap<HalfEdgeMapTag, HalfEdge> halfEdges = GetHalfEdges(mesh);

        AssertThat(face.IsValid).IsTrue();
        AssertThat(faceEdges.Count).IsEqual(3);
        AssertThat(halfEdges.Count).IsEqual(6);
        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(b))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(c))).IsEqual(2);
        for (int index = 0; index < faceEdges.Count; index++)
        {
            HalfEdge* edge = halfEdges.Get(faceEdges[index]);
            AssertThat(edge->Origin == vertices[index]).IsTrue();
            AssertThat(edge->UV).IsEqual(cornerUVs[index]);
        }
    }

    [TestCase]
    public void AddFaceSplicesAdjacentFaceIntoBoundary()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(1f, 1f, 0f));

        FaceID first = mesh.AddFace(new VertexID[] { a, b, c });
        FaceID second = mesh.AddFace(new VertexID[] { b, a, d });

        AssertThat(first.IsValid).IsTrue();
        AssertThat(second.IsValid).IsTrue();
        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(b))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(c))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(d))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(first))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(second))).IsEqual(3);
    }

    [TestCase]
    public void EdgesEnumeratesEachUndirectedEdgeOnce()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(1f, 1f, 0f));
        mesh.AddFace(new VertexID[] { a, b, c });
        mesh.AddFace(new VertexID[] { b, a, d });

        AssertThat(Count(mesh.Edges())).IsEqual(5);
        SlotMap<HalfEdgeMapTag, HalfEdge> halfEdges = GetHalfEdges(mesh);
        foreach (MeshEdge edge in mesh.Edges())
        {
            HalfEdge* firstHalfEdge = halfEdges.Get(edge.First);
            HalfEdge* secondHalfEdge = halfEdges.Get(edge.Second);
            (VertexID first, VertexID second) = mesh.GetVertices(edge);

            AssertThat(firstHalfEdge->Twin == edge.Second).IsTrue();
            AssertThat(secondHalfEdge->Twin == edge.First).IsTrue();
            AssertThat(first != second).IsTrue();
        }
        AssertThat(mesh.GetVertexPosition(d)).IsEqual(new Vector3(1f, 1f, 0f));
    }

    [TestCase]
    public void FacesEnumeratesOnlyLiveFaceHandles()
    {
        using HalfEdgeMesh mesh = new();
        AssertThat(mesh.Faces().GetEnumerator().MoveNext()).IsFalse();

        VertexID a = mesh.AddVertex(Vector3.Zero);
        VertexID b = mesh.AddVertex(Vector3.Right);
        VertexID c = mesh.AddVertex(Vector3.Up);
        VertexID d = mesh.AddVertex(Vector3.Down);
        FaceID first = mesh.AddFace([a, b, c]);
        FaceID second = mesh.AddFace([b, a, d]);

        HalfEdgeMesh.FacesView.Enumerator faces = mesh.Faces().GetEnumerator();
        AssertThat(faces.MoveNext() && faces.Current == first).IsTrue();
        AssertThat(faces.MoveNext() && faces.Current == second).IsTrue();
        AssertThat(faces.MoveNext()).IsFalse();

        mesh.DeleteFaces([first]);
        faces = mesh.Faces().GetEnumerator();
        AssertThat(faces.MoveNext() && faces.Current == second).IsTrue();
        AssertThat(faces.MoveNext()).IsFalse();
    }

    [TestCase]
    public void GetVerticesRejectsEdgeFromAnotherMesh()
    {
        using HalfEdgeMesh first = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        using HalfEdgeMesh second = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));
        HalfEdgeMesh.EdgesView.Enumerator edges = first.Edges().GetEnumerator();
        AssertThat(edges.MoveNext()).IsTrue();
        MeshEdge edge = edges.Current;

        AssertThat(Throws<ArgumentException>(() => second.GetVertices(edge))).IsTrue();
        AssertThat(Throws<ArgumentException>(() => first.GetVertices(default))).IsTrue();
    }

    [TestCase]
    public void AddFaceRejectsOccupiedDirectedEdgeWithoutMutation()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(1f, 1f, 0f));
        FaceID first = mesh.AddFace(new VertexID[] { a, b, c });
        int halfEdgeCount = GetHalfEdges(mesh).Count;
        int faceCount = GetFaces(mesh).Count;

        FaceID conflicting = mesh.AddFace(new VertexID[] { a, b, d });

        AssertThat(first.IsValid).IsTrue();
        AssertThat(conflicting.IsValid).IsFalse();
        AssertThat(GetHalfEdges(mesh).Count).IsEqual(halfEdgeCount);
        AssertThat(GetFaces(mesh).Count).IsEqual(faceCount);
        AssertThat(Count(mesh.HalfEdges(d))).IsEqual(0);
    }

    [TestCase]
    public void AddFaceRejectsDisconnectedVertexFan()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(-1f, 0f, 0f));
        VertexID e = mesh.AddVertex(new Vector3(0f, -1f, 0f));

        FaceID first = mesh.AddFace(new VertexID[] { a, b, c });
        FaceID disconnected = mesh.AddFace(new VertexID[] { a, d, e });

        AssertThat(first.IsValid).IsTrue();
        AssertThat(disconnected.IsValid).IsFalse();
        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(d))).IsEqual(0);
        AssertThat(Count(mesh.HalfEdges(e))).IsEqual(0);
    }

    [TestCase]
    public void AddFaceCanConsumeEntireBoundaryLoop()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));

        FaceID front = mesh.AddFace(new VertexID[] { a, b, c });
        FaceID back = mesh.AddFace(new VertexID[] { b, a, c });

        AssertThat(front.IsValid).IsTrue();
        AssertThat(back.IsValid).IsTrue();
        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(b))).IsEqual(2);
        AssertThat(Count(mesh.HalfEdges(c))).IsEqual(2);
    }

    [TestCase]
    public void AddFaceGeneratesNormalizedPlanarUVs()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 2f));
        VertexID b = mesh.AddVertex(new Vector3(2f, 0f, 2f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 2f, 2f));

        FaceID face = mesh.AddFace(new VertexID[] { a, b, c });
        List<HalfEdgeID> faceEdges = Collect(mesh.HalfEdges(face));
        SlotMap<HalfEdgeMapTag, HalfEdge> halfEdges = GetHalfEdges(mesh);

        AssertThat(face.IsValid).IsTrue();
        AssertThat(halfEdges.Get(faceEdges[0])->UV).IsEqual(new Vector2(0f, 0f));
        AssertThat(halfEdges.Get(faceEdges[1])->UV).IsEqual(new Vector2(1f, 0f));
        AssertThat(halfEdges.Get(faceEdges[2])->UV).IsEqual(new Vector2(0f, 1f));
    }

    [TestCase]
    public void AddFaceBuildsClosedTetrahedralManifold()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));
        VertexID d = mesh.AddVertex(new Vector3(0f, 0f, 1f));
        VertexID[][] faces =
        [
            [a, b, c],
            [b, a, d],
            [c, b, d],
            [a, c, d],
        ];

        foreach (VertexID[] vertices in faces)
        {
            FaceID face = mesh.AddFace(vertices);
            AssertThat(face.IsValid).IsTrue();
            AssertThat(Count(mesh.HalfEdges(face))).IsEqual(3);
        }

        AssertThat(Count(mesh.HalfEdges(a))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(b))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(c))).IsEqual(3);
        AssertThat(Count(mesh.HalfEdges(d))).IsEqual(3);
    }

    [TestCase]
    public void AddFaceRejectsMalformedInputsWithoutMutation()
    {
        using HalfEdgeMesh mesh = new();
        VertexID a = mesh.AddVertex(new Vector3(0f, 0f, 0f));
        VertexID b = mesh.AddVertex(new Vector3(1f, 0f, 0f));
        VertexID c = mesh.AddVertex(new Vector3(0f, 1f, 0f));

        AssertThat(mesh.AddFace(new VertexID[] { a, b }).IsValid).IsFalse();
        AssertThat(mesh.AddFace(new VertexID[] { a, b, a }).IsValid).IsFalse();
        AssertThat(
                mesh.AddFace(
                    new VertexID[] { a, b, c },
                    new Vector2[] { Vector2.Zero, Vector2.Right }
                ).IsValid
            )
            .IsFalse();
        AssertThat(mesh.AddFace(new VertexID[] { a, b, default }).IsValid).IsFalse();
        AssertThat(GetHalfEdges(mesh).Count).IsEqual(0);
        AssertThat(GetFaces(mesh).Count).IsEqual(0);
    }

    [TestCase]
    public void AddFaceUsesPooledScratchForLargePolygon()
    {
        const int vertexCount = 65;
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices = new VertexID[vertexCount];
        for (int index = 0; index < vertexCount; index++)
        {
            float angle = Mathf.Tau * index / vertexCount;
            vertices[index] = mesh.AddVertex(new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0f));
        }

        FaceID face = mesh.AddFace(vertices);

        AssertThat(face.IsValid).IsTrue();
        AssertThat(Count(mesh.HalfEdges(face))).IsEqual(vertexCount);
        AssertThat(Count(mesh.HalfEdges(vertices[0]))).IsEqual(2);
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

    private static int Count(HalfEdgeMesh.EdgesView view)
    {
        int count = 0;
        foreach (MeshEdge _ in view)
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

    private static SlotMap<VertexMapTag, Vertex> GetVertices(HalfEdgeMesh mesh)
    {
        return (SlotMap<VertexMapTag, Vertex>)VerticesField.GetValue(mesh)!;
    }

    private static SlotMap<HalfEdgeMapTag, HalfEdge> GetHalfEdges(HalfEdgeMesh mesh)
    {
        return (SlotMap<HalfEdgeMapTag, HalfEdge>)HalfEdgesField.GetValue(mesh)!;
    }

    private static SlotMap<FaceMapTag, Face> GetFaces(HalfEdgeMesh mesh)
    {
        return (SlotMap<FaceMapTag, Face>)FacesField.GetValue(mesh)!;
    }

    private static FieldInfo GetMapField(string name)
    {
        return typeof(HalfEdgeMesh).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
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
}
