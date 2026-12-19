using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace TREditor.Mesh;

internal sealed unsafe partial class HalfEdgeMesh
{
    public bool ContainsVertex(VertexID vertex) => _vertices.Contains(vertex);

    // Record the entire edit so an unsuccessful bridge or collapse leaves the mesh intact.
    public MeshPatch MergeVertices(ReadOnlySpan<VertexID> vertices, VertexID target, Vector3 position)
    {
        Debug.Assert(vertices.Length >= 2);
        HashSet<VertexID> selected = new(vertices.Length);
        foreach (VertexID vertex in vertices)
        {
            Debug.Assert(ContainsVertex(vertex));
            bool added = selected.Add(vertex);
            Debug.Assert(added);
        }
        Debug.Assert(selected.Contains(target));

        if (!position.IsFinite())
        {
            throw new ArgumentException("The merge position must be finite.");
        }

        using MeshRecording recording = BeginRecording();
        HashSet<VertexID> connected = ConnectedSelectedVertices(target, selected);
        while (connected.Count != selected.Count)
        {
            if (!TryBridgeSelectedVertices(selected, connected))
            {
                throw new ArgumentException(
                    "The selected vertex islands cannot be connected across shared faces."
                );
            }
            connected = ConnectedSelectedVertices(target, selected);
        }

        selected.Remove(target);
        while (selected.Count > 0)
        {
            HalfEdgeID edge = FindSelectedEdge(target, selected);
            if (edge.IsValid)
            {
                VertexID source = GetDestination(edge);
                CollapseEdgeIntoOrigin(edge);
                selected.Remove(source);
                continue;
            }

            // Removing a triangle and its unsupported edges can leave selected vertices isolated.
            int previousCount = selected.Count;
            selected.RemoveWhere(vertex =>
            {
                if (!IsVertexIsolated(vertex))
                {
                    return false;
                }
                _vertices.Remove(vertex);
                return true;
            });
            if (selected.Count == previousCount)
            {
                throw new ArgumentException(
                    "The selected vertices became disconnected while collapsing."
                );
            }
        }

        SetVertexPosition(target, position);
        return recording.Commit();
    }

    private HalfEdgeID FindSelectedEdge(VertexID target, HashSet<VertexID> selected)
    {
        foreach (HalfEdgeID edge in HalfEdges(target))
        {
            if (selected.Contains(GetDestination(edge)))
            {
                return edge;
            }
        }
        return default;
    }

    private HashSet<VertexID> ConnectedSelectedVertices(VertexID target, HashSet<VertexID> selected)
    {
        HashSet<VertexID> connected = [target];
        Queue<VertexID> pending = new();
        pending.Enqueue(target);
        while (pending.TryDequeue(out VertexID vertex))
        {
            foreach (HalfEdgeID edge in HalfEdges(vertex))
            {
                VertexID other = GetDestination(edge);
                if (selected.Contains(other) && connected.Add(other))
                {
                    pending.Enqueue(other);
                }
            }
        }
        return connected;
    }

    private bool TryBridgeSelectedVertices(HashSet<VertexID> selected, HashSet<VertexID> connected)
    {
        List<HalfEdgeID> corners = [];
        for (int index = 0; index < _faces.Count; index++)
        {
            FaceID face = _faces.HandleAt(index);
            corners.Clear();
            foreach (HalfEdgeID corner in HalfEdges(face))
            {
                corners.Add(corner);
            }

            foreach (HalfEdgeID first in corners)
            {
                HalfEdge firstData = *_halfEdges.Get(first);
                if (!connected.Contains(firstData.Origin))
                {
                    continue;
                }

                foreach (HalfEdgeID second in corners)
                {
                    VertexID other = GetOrigin(second);
                    if (
                        second != firstData.Previous
                        && second != firstData.Next
                        && selected.Contains(other)
                        && !connected.Contains(other)
                    )
                    {
                        SplitFace(face, first, second);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private void SplitFace(FaceID face, HalfEdgeID first, HalfEdgeID second)
    {
        HalfEdge firstCorner = *_halfEdges.Get(first);
        HalfEdge secondCorner = *_halfEdges.Get(second);
        Debug.Assert(!FindHalfEdge(firstCorner.Origin, secondCorner.Origin).IsValid);

        FaceID newFace = _faces.Add(new Face { Boundary = second });
        HalfEdgeID firstToSecond = _halfEdges.Add();
        HalfEdgeID secondToFirst = _halfEdges.Add(new HalfEdge
        {
            Origin = secondCorner.Origin,
            Twin = firstToSecond,
            Face = face,
            UV = secondCorner.UV,
        });
        *_halfEdges.GetMutable(firstToSecond) = new HalfEdge
        {
            Origin = firstCorner.Origin,
            Twin = secondToFirst,
            Face = newFace,
            UV = firstCorner.UV,
        };

        for (HalfEdgeID corner = second; corner != first; corner = _halfEdges.Get(corner)->Next)
        {
            _halfEdges.GetMutable(corner)->Face = newFace;
        }

        LinkHalfEdges(firstCorner.Previous, firstToSecond);
        LinkHalfEdges(firstToSecond, second);
        LinkHalfEdges(secondCorner.Previous, secondToFirst);
        LinkHalfEdges(secondToFirst, first);
        _faces.GetMutable(face)->Boundary = first;
    }

    // Contract the edge into its origin, retaining surviving face and half-edge handles.
    private void CollapseEdgeIntoOrigin(HalfEdgeID targetToSource)
    {
        HalfEdge targetEdge = *_halfEdges.Get(targetToSource);
        HalfEdgeID sourceToTarget = targetEdge.Twin;
        VertexID target = targetEdge.Origin;
        VertexID source = GetOrigin(sourceToTarget);

        HashSet<HalfEdgeID> deletedEdges = [sourceToTarget, targetToSource];
        List<FaceID> deletedFaces = [];
        List<(HalfEdgeID First, HalfEdgeID Second)> stitchedEdges = [];
        HashSet<HalfEdgeID> detached = [];
        HashSet<VertexID> triangleOpposites = [];
        ConsiderSide(sourceToTarget);
        ConsiderSide(targetToSource);

        List<HalfEdgeID> sourceOutgoing = [];
        HashSet<VertexID> targetNeighbors = [];
        foreach (HalfEdgeID edge in HalfEdges(target))
        {
            targetNeighbors.Add(GetDestination(edge));
        }
        HashSet<VertexID> commonNeighbors = [];
        foreach (HalfEdgeID edge in HalfEdges(source))
        {
            sourceOutgoing.Add(edge);
            VertexID neighbor = GetDestination(edge);
            if (targetNeighbors.Contains(neighbor))
            {
                commonNeighbors.Add(neighbor);
            }
        }
        const string invalidCollapse =
            "Collapsing the edge would create duplicate edges or a disconnected vertex fan.";
        if (!commonNeighbors.SetEquals(triangleOpposites))
        {
            throw new ArgumentException(invalidCollapse);
        }

        foreach ((HalfEdgeID first, HalfEdgeID second) in stitchedEdges)
        {
            if (!GetFace(first).IsValid && !GetFace(second).IsValid)
            {
                deletedEdges.Add(first);
                deletedEdges.Add(second);
                detached.Add(first);
                detached.Add(second);
            }
        }

        Dictionary<VertexID, int> affectedVertices = new() { [target] = 0 };
        foreach (HalfEdgeID edge in deletedEdges)
        {
            VertexID origin = GetOrigin(edge);
            if (origin != source)
            {
                affectedVertices.TryAdd(origin, 0);
            }
        }

        if (targetEdge.Face.IsValid && !deletedFaces.Contains(targetEdge.Face))
        {
            _halfEdges.GetMutable(targetEdge.Next)->UV = targetEdge.UV;
        }
        foreach (HalfEdgeID edge in detached)
        {
            DetachHalfEdge(edge);
        }
        foreach ((HalfEdgeID first, HalfEdgeID second) in stitchedEdges)
        {
            if (!deletedEdges.Contains(first))
            {
                _halfEdges.GetMutable(first)->Twin = second;
                _halfEdges.GetMutable(second)->Twin = first;
            }
        }
        foreach (HalfEdgeID edge in sourceOutgoing)
        {
            if (!deletedEdges.Contains(edge))
            {
                _halfEdges.GetMutable(edge)->Origin = target;
            }
        }
        foreach (FaceID face in deletedFaces)
        {
            _faces.Remove(face);
        }
        foreach (HalfEdgeID edge in deletedEdges)
        {
            _halfEdges.Remove(edge);
        }
        _vertices.Remove(source);

        if (!ResetOutgoingHalfEdges(affectedVertices))
        {
            throw new ArgumentException(invalidCollapse);
        }

        void ConsiderSide(HalfEdgeID edge)
        {
            HalfEdge data = *_halfEdges.Get(edge);
            HalfEdge next = *_halfEdges.Get(data.Next);
            if (!data.Face.IsValid || next.Next != data.Previous)
            {
                detached.Add(edge);
                return;
            }

            HalfEdge previous = *_halfEdges.Get(data.Previous);
            deletedFaces.Add(data.Face);
            deletedEdges.Add(data.Next);
            deletedEdges.Add(data.Previous);
            stitchedEdges.Add((next.Twin, previous.Twin));
            triangleOpposites.Add(previous.Origin);
        }
    }

    private void DetachHalfEdge(HalfEdgeID edge)
    {
        HalfEdge data = *_halfEdges.Get(edge);
        LinkHalfEdges(data.Previous, data.Next);
        if (data.Face.IsValid && _faces.Get(data.Face)->Boundary == edge)
        {
            _faces.GetMutable(data.Face)->Boundary = data.Next;
        }
    }

    private bool ResetOutgoingHalfEdges(Dictionary<VertexID, int> affectedVertices)
    {
        foreach (VertexID vertex in affectedVertices.Keys)
        {
            _vertices.GetMutable(vertex)->Outgoing = default;
        }
        for (int index = 0; index < _halfEdges.Count; index++)
        {
            HalfEdgeID edge = _halfEdges.HandleAt(index);
            VertexID origin = GetOrigin(edge);
            if (affectedVertices.TryGetValue(origin, out int count))
            {
                if (count == 0)
                {
                    _vertices.GetMutable(origin)->Outgoing = edge;
                }
                affectedVertices[origin] = count + 1;
            }
        }

        // An interior edge can join boundary vertices whose surviving faces form separate fans.
        foreach ((VertexID vertex, int expectedCount) in affectedVertices)
        {
            int count = 0;
            foreach (HalfEdgeID _ in HalfEdges(vertex))
            {
                count++;
            }
            if (count != expectedCount)
            {
                return false;
            }
        }
        return true;
    }
}
