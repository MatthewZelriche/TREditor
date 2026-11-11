using System;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class HalfEdgeMeshTriangulationTest
{
    [TestCase]
    public void CreatesIndexedFlatShadedBoxGeometry()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(2f, 4f, 6f))
        );

        TriangulatedMesh result = mesh.Triangulate();

        AssertThat(result.Vertices.Length).IsEqual(24);
        AssertThat(result.Normals.Length).IsEqual(result.Vertices.Length);
        AssertThat(result.UVs.Length).IsEqual(result.Vertices.Length);
        AssertThat(result.Indices.Length).IsEqual(36);
        for (int index = 0; index < result.Vertices.Length; index++)
        {
            AssertThat(Mathf.IsEqualApprox(result.Normals[index].Length(), 1f)).IsTrue();
            AssertThat(result.Vertices[index].Dot(result.Normals[index]) > 0f).IsTrue();
        }
        for (int index = 0; index < result.Indices.Length; index += 3)
        {
            int a = result.Indices[index];
            int b = result.Indices[index + 1];
            int c = result.Indices[index + 2];
            Vector3 geometricNormal = (result.Vertices[b] - result.Vertices[a]).Cross(
                result.Vertices[c] - result.Vertices[a]
            );
            AssertThat(geometricNormal.Dot(result.Normals[a]) < 0f).IsTrue();
        }
    }

    [TestCase]
    public void TriangulatesOneFace()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(new Vector3(2f, 4f, 6f))
        );

        TriangulatedMesh result = mesh.Triangulate(new FaceID(0));

        AssertThat(result.Vertices.Length).IsEqual(4);
        AssertThat(result.Normals.Length).IsEqual(4);
        AssertThat(result.UVs.Length).IsEqual(4);
        AssertThat(result.Indices.Length).IsEqual(6);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void BuildsRenderMeshFromTriangulation()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(new BoxDescription(Vector3.One));

        ArrayMesh? renderMesh = mesh.Triangulate().ToArrayMesh();

        AssertThat(renderMesh).IsNotNull();
        AssertThat(renderMesh!.GetSurfaceCount()).IsEqual(1);
        AssertThat(renderMesh.GetFaces().Length).IsEqual(36);
    }

    [TestCase]
    public void EmptyTriangulationHasNoRenderMesh()
    {
        using HalfEdgeMesh mesh = new();

        AssertThat(mesh.Triangulate().ToArrayMesh()).IsNull();
    }

    [TestCase]
    public void UsesTriangleFansForCylinderFaces()
    {
        const int radialSegments = 8;
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateCylinder(
            new CylinderDescription(2f, 6f, radialSegments)
        );

        TriangulatedMesh result = mesh.Triangulate();

        AssertThat(result.Vertices.Length).IsEqual(48);
        AssertThat(result.Normals.Length).IsEqual(result.Vertices.Length);
        AssertThat(result.UVs.Length).IsEqual(result.Vertices.Length);
        AssertThat(result.Indices.Length).IsEqual(84);
    }

    [TestCase]
    public void EarClipsConcaveFaces()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices =
        [
            mesh.AddVertex(new Vector3(0f, 0f, 0f)),
            mesh.AddVertex(new Vector3(2f, 0f, 0f)),
            mesh.AddVertex(new Vector3(2f, 1f, 0f)),
            mesh.AddVertex(new Vector3(1f, 1f, 0f)),
            mesh.AddVertex(new Vector3(1f, 2f, 0f)),
            mesh.AddVertex(new Vector3(0f, 2f, 0f)),
        ];
        AssertThat(mesh.AddFace(vertices).IsValid).IsTrue();

        TriangulatedMesh result = mesh.Triangulate();

        AssertThat(result.Vertices.Length).IsEqual(6);
        AssertThat(result.Indices.Length).IsEqual(12);
        double area = 0d;
        for (int index = 0; index < result.Indices.Length; index += 3)
        {
            Vector3 a = result.Vertices[result.Indices[index]];
            Vector3 b = result.Vertices[result.Indices[index + 1]];
            Vector3 c = result.Vertices[result.Indices[index + 2]];
            double triangleArea =
                (((double)b.X - a.X) * (c.Y - a.Y) - ((double)b.Y - a.Y) * (c.X - a.X))
                / 2d;
            AssertThat(triangleArea < 0d).IsTrue();
            area -= triangleArea;
        }
        AssertThat(Math.Abs(area - 3d) < 1e-6).IsTrue();
    }

    [TestCase]
    public void SkipsDegenerateFaces()
    {
        using HalfEdgeMesh mesh = new();
        VertexID[] vertices =
        [
            mesh.AddVertex(new Vector3(0f, 0f, 0f)),
            mesh.AddVertex(new Vector3(1f, 0f, 0f)),
            mesh.AddVertex(new Vector3(2f, 0f, 0f)),
        ];
        AssertThat(mesh.AddFace(vertices).IsValid).IsTrue();

        TriangulatedMesh result = mesh.Triangulate();

        AssertThat(result.Vertices.Length).IsEqual(0);
        AssertThat(result.Normals.Length).IsEqual(0);
        AssertThat(result.UVs.Length).IsEqual(0);
        AssertThat(result.Indices.Length).IsEqual(0);
    }

    [TestCase]
    public void ReturnsEmptyGeometryForEmptyMesh()
    {
        using HalfEdgeMesh mesh = new();

        TriangulatedMesh result = mesh.Triangulate();

        AssertThat(result.Vertices.Length).IsEqual(0);
        AssertThat(result.Normals.Length).IsEqual(0);
        AssertThat(result.UVs.Length).IsEqual(0);
        AssertThat(result.Indices.Length).IsEqual(0);
    }
}
