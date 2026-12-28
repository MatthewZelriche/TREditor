using System;
using System.Collections.Generic;
using Godot;

namespace TREditor.Mesh.Utils;

internal sealed class MeshTriangleTree
{
    private static readonly IComparer<MeshTriangle>[] Comparers = [ByAxis(0), ByAxis(1), ByAxis(2)];
    private readonly MeshTriangle[] _triangles;
    private readonly Node? _root;

    public MeshTriangleTree(MeshTriangle[] triangles)
    {
        _triangles = triangles;
        _root = triangles.Length > 0 ? Build(0, triangles.Length) : null;
    }

    public bool HasOverlap() => _root is not null && Overlaps(_root, _root);

    public bool Overlaps(MeshTriangle triangle) => _root is not null && Overlaps(_root, triangle);

    private bool Overlaps(Node node, MeshTriangle triangle)
    {
        if (!node.Bounds.Intersects(triangle.Bounds))
        {
            return false;
        }
        if (node.Left is { } left)
        {
            return Overlaps(left, triangle) || Overlaps(node.Right!, triangle);
        }
        for (int i = node.First; i < node.First + node.Count; i++)
        {
            MeshTriangle other = _triangles[i];
            if (other.Bounds.Intersects(triangle.Bounds) && other.Overlaps(triangle))
            {
                return true;
            }
        }
        return false;
    }

    private static IComparer<MeshTriangle> ByAxis(int axis) =>
        Comparer<MeshTriangle>.Create((a, b) => a.Center[axis].CompareTo(b.Center[axis]));

    private Node Build(int first, int count)
    {
        Aabb bounds = _triangles[first].Bounds;
        for (int index = first + 1; index < first + count; index++)
        {
            bounds = bounds.Merge(_triangles[index].Bounds);
        }
        if (count <= 8)
        {
            return new Node(bounds, first, count);
        }

        Array.Sort(_triangles, first, count, Comparers[(int)bounds.Size.MaxAxisIndex()]);
        int left = count / 2;
        return new Node(
            bounds,
            first,
            count,
            Build(first, left),
            Build(first + left, count - left)
        );
    }

    private bool Overlaps(Node first, Node second)
    {
        if (!first.Bounds.Intersects(second.Bounds))
        {
            return false;
        }
        if (first == second && first.Left is { } left)
        {
            Node right = first.Right!;
            return Overlaps(left, left) || Overlaps(left, right) || Overlaps(right, right);
        }
        if (first.Left is not null && (second.Left is null || first.Count >= second.Count))
        {
            return Overlaps(first.Left, second) || Overlaps(first.Right!, second);
        }
        if (second.Left is not null)
        {
            return Overlaps(first, second.Left) || Overlaps(first, second.Right!);
        }

        for (int i = first.First; i < first.First + first.Count; i++)
        {
            int start = first == second ? i + 1 : second.First;
            for (int j = start; j < second.First + second.Count; j++)
            {
                MeshTriangle a = _triangles[i];
                MeshTriangle b = _triangles[j];
                if (a.Bounds.Intersects(b.Bounds) && a.Overlaps(b))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private sealed class Node(
        Aabb bounds,
        int first,
        int count,
        Node? left = null,
        Node? right = null
    )
    {
        public Aabb Bounds { get; } = bounds;
        public int First { get; } = first;
        public int Count { get; } = count;
        public Node? Left { get; } = left;
        public Node? Right { get; } = right;
    }
}
