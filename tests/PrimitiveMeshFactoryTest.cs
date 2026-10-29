using System;
using System.Reflection;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using TREditor.Mesh.Storage;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed unsafe class PrimitiveMeshFactoryTest
{
    private static readonly FieldInfo VerticesField = GetMapField("_vertices");

    [TestCase]
    public void CreatesCenteredBox()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(2f, 4f, 6f))
        );
        SlotMap<VertexMapTag, Vertex> vertices = GetVertices(mesh);

        AssertThat(vertices.Count).IsEqual(8);
        AssertThat(vertices.Get(new VertexID(0))->Position).IsEqual(new Vector3(-1f, -2f, -3f));
        AssertThat(vertices.Get(new VertexID(6))->Position).IsEqual(new Vector3(1f, 2f, 3f));
        for (ulong index = 0; index < 8; index++)
        {
            AssertThat(Count(mesh.HalfEdges(new VertexID(index)))).IsEqual(3);
        }
        for (ulong index = 0; index < 6; index++)
        {
            AssertThat(Count(mesh.HalfEdges(new FaceID(index)))).IsEqual(4);
        }
    }

    [TestCase]
    public void CreatesCappedYAxisCylinder()
    {
        const int radialSegments = 8;
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateCylinder(
            new CylinderDescription(2f, 6f, radialSegments)
        );
        SlotMap<VertexMapTag, Vertex> vertices = GetVertices(mesh);

        AssertThat(vertices.Count).IsEqual(radialSegments * 2);
        for (ulong index = 0; index < radialSegments * 2; index++)
        {
            Vector3 position = vertices.Get(new VertexID(index))->Position;
            float radialDistance = MathF.Sqrt(
                (position.X * position.X) + (position.Z * position.Z)
            );
            AssertThat(Mathf.IsEqualApprox(radialDistance, 2f)).IsTrue();
            AssertThat(Mathf.IsEqualApprox(MathF.Abs(position.Y), 3f)).IsTrue();
            AssertThat(Count(mesh.HalfEdges(new VertexID(index)))).IsEqual(3);
        }
        for (ulong index = 0; index < radialSegments; index++)
        {
            AssertThat(Count(mesh.HalfEdges(new FaceID(index)))).IsEqual(4);
        }
        AssertThat(Count(mesh.HalfEdges(new FaceID(radialSegments)))).IsEqual(radialSegments);
        AssertThat(Count(mesh.HalfEdges(new FaceID(radialSegments + 1)))).IsEqual(radialSegments);
    }

    [TestCase]
    public void RejectsDegenerateAndNonFiniteDescriptions()
    {
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateBox(
                        new BoxDescription(new Vector3(1f, 0f, 1f))
                    )
                )
            )
            .IsTrue();
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateBox(
                        new BoxDescription(new Vector3(float.NaN, 1f, 1f))
                    )
                )
            )
            .IsTrue();
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateCylinder(new CylinderDescription(0f, 1f, 8))
                )
            )
            .IsTrue();
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateCylinder(new CylinderDescription(1f, 0f, 8))
                )
            )
            .IsTrue();
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateCylinder(new CylinderDescription(1f, 1f, 2))
                )
            )
            .IsTrue();
        AssertThat(
                Throws<ArgumentOutOfRangeException>(() =>
                    PrimitiveMeshFactory.CreateCylinder(
                        new CylinderDescription(float.PositiveInfinity, 1f, 8)
                    )
                )
            )
            .IsTrue();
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
}
