using System;
using Godot;
using TREditor.Mesh.Utils;

namespace TREditor.Mesh;

internal static class PrimitiveMeshFactory
{
    public static HalfEdgeMesh CreateBox(BoxDescription description)
    {
        Vector3 size = description.Size;
        if (!size.IsFinite() || size.X <= 0f || size.Y <= 0f || size.Z <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Box size must have finite, positive components."
            );
        }

        HalfEdgeMesh mesh = new();
        try
        {
            using MeshRecording recording = mesh.BeginRecording();
            Vector3 halfSize = size / 2f;
            Span<VertexID> vertices = stackalloc VertexID[8];
            vertices[0] = mesh.AddVertex(new Vector3(-halfSize.X, -halfSize.Y, -halfSize.Z));
            vertices[1] = mesh.AddVertex(new Vector3(halfSize.X, -halfSize.Y, -halfSize.Z));
            vertices[2] = mesh.AddVertex(new Vector3(halfSize.X, halfSize.Y, -halfSize.Z));
            vertices[3] = mesh.AddVertex(new Vector3(-halfSize.X, halfSize.Y, -halfSize.Z));
            vertices[4] = mesh.AddVertex(new Vector3(-halfSize.X, -halfSize.Y, halfSize.Z));
            vertices[5] = mesh.AddVertex(new Vector3(halfSize.X, -halfSize.Y, halfSize.Z));
            vertices[6] = mesh.AddVertex(new Vector3(halfSize.X, halfSize.Y, halfSize.Z));
            vertices[7] = mesh.AddVertex(new Vector3(-halfSize.X, halfSize.Y, halfSize.Z));
            // csharpier-ignore
            ReadOnlySpan<int> faceIndices =
            [
                0, 1, 5, 4,
                3, 7, 6, 2,
                0, 3, 2, 1,
                4, 5, 6, 7,
                0, 4, 7, 3,
                1, 2, 6, 5,
            ];
            Span<VertexID> faceVertices = stackalloc VertexID[4];
            for (int faceIndex = 0; faceIndex < 6; faceIndex++)
            {
                int offset = faceIndex * faceVertices.Length;
                for (int corner = 0; corner < faceVertices.Length; corner++)
                {
                    faceVertices[corner] = vertices[faceIndices[offset + corner]];
                }

                if (!mesh.AddFace(faceVertices).IsValid)
                {
                    throw new InvalidOperationException("Could not construct box topology.");
                }
            }

            recording.Commit();
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }

    public static HalfEdgeMesh CreateCylinder(CylinderDescription description)
    {
        if (!float.IsFinite(description.Radius) || description.Radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder radius must be finite and positive."
            );
        }
        if (!float.IsFinite(description.Height) || description.Height <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder height must be finite and positive."
            );
        }
        if (description.RadialSegments < 3)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder radial segment count must be at least three."
            );
        }

        int radialSegments = description.RadialSegments;
        int ringVertexCount = checked(radialSegments * 2);
        HalfEdgeMesh mesh = new();
        try
        {
            using PooledBuffer<VertexID> ringBuffer = new(ringVertexCount);
            Span<VertexID> rings = ringBuffer.Span;
            Span<VertexID> bottom = rings[..radialSegments];
            Span<VertexID> top = rings[radialSegments..];

            using MeshRecording recording = mesh.BeginRecording();
            float halfHeight = description.Height / 2f;
            for (int index = 0; index < radialSegments; index++)
            {
                float angle = MathF.Tau * index / radialSegments;
                float x = MathF.Cos(angle) * description.Radius;
                float z = MathF.Sin(angle) * description.Radius;
                bottom[index] = mesh.AddVertex(new Vector3(x, -halfHeight, z));
                top[index] = mesh.AddVertex(new Vector3(x, halfHeight, z));
            }

            Span<VertexID> side = stackalloc VertexID[4];
            for (int index = 0; index < radialSegments; index++)
            {
                int next = (index + 1) % radialSegments;
                side[0] = bottom[index];
                side[1] = top[index];
                side[2] = top[next];
                side[3] = bottom[next];
                if (!mesh.AddFace(side).IsValid)
                {
                    throw new InvalidOperationException(
                        "Could not construct cylinder side topology."
                    );
                }
            }

            if (!mesh.AddFace(bottom).IsValid)
            {
                throw new InvalidOperationException(
                    "Could not construct cylinder bottom topology."
                );
            }
            top.Reverse();
            if (!mesh.AddFace(top).IsValid)
            {
                throw new InvalidOperationException("Could not construct cylinder top topology.");
            }

            recording.Commit();
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }
}
