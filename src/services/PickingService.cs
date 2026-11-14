using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;
using TREditor.Utils;

public readonly record struct ObjectHitResult(
    Guid MeshId,
    Vector3 Position,
    Vector3 Normal,
    float Distance,
    int FaceIndex
);

public readonly record struct ComponentHitResult(
    Guid MeshId,
    ulong ComponentId,
    Vector3 Position,
    Vector3 Normal,
    float Distance
);

class PickingService : IDisposable
{
    private const uint PickingCollisionLayer = 1u << 31;

    private readonly Node3D _pickingRoot;
    private readonly ScreenSpaceApertureCast3D _apertureCast;
    private readonly Dictionary<Guid, PickingEntry> _entries = [];
    private readonly Dictionary<ulong, Guid> _colliderMeshIds = [];
    private bool _disposed;

    public PickingService(Node3D worldRoot)
    {
        ArgumentNullException.ThrowIfNull(worldRoot);

        _pickingRoot = new Node3D { Name = "Picking" };
        worldRoot.AddChild(_pickingRoot);
        _apertureCast = new ScreenSpaceApertureCast3D(
            worldRoot,
            PickingCollisionLayer
        );
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearEntries();
        _apertureCast.Dispose();
        _pickingRoot.Free();
    }

    public void AddMesh(
        Guid id,
        Transform3D transform,
        HalfEdgeMesh mesh,
        TriangulatedMesh triangulated
    )
    {
        PickingEntry entry = new(id, _pickingRoot, transform, mesh);
        _entries.Add(id, entry);
        _colliderMeshIds.Add(entry.Body.GetInstanceId(), id);
        UpdateGeometry(id, mesh, triangulated);
    }

    public void RemoveMesh(Guid id)
    {
        PickingEntry entry = _entries[id];
        _colliderMeshIds.Remove(entry.Body.GetInstanceId());
        _entries.Remove(id);
        entry.Dispose();
    }

    public void UpdateGeometry(Guid id, HalfEdgeMesh mesh, TriangulatedMesh triangulated)
    {
        Vector3[] collisionFaces = new Vector3[triangulated.Indices.Length];
        for (int index = 0; index < triangulated.Indices.Length; index++)
        {
            collisionFaces[index] = triangulated.Vertices[triangulated.Indices[index]];
        }

        PickingEntry entry = _entries[id];
        entry.Shape.Data = collisionFaces;
        entry.UpdateGeometry(mesh, triangulated);
    }

    public void UpdateTransform(Guid id, Transform3D transform)
    {
        _entries[id].Body.Transform = transform;
    }

    public ObjectHitResult? PickObject(Ray ray)
    {
        if (_apertureCast.CastRay(ray) is not { } hit)
        {
            return null;
        }

        if (!_colliderMeshIds.TryGetValue(hit.ColliderId, out Guid meshId))
        {
            return null;
        }

        return new ObjectHitResult(
            meshId,
            hit.Position,
            hit.Normal,
            hit.Distance,
            hit.FaceIndex
        );
    }

    public ComponentHitResult? PickComponent(ComponentPickQuery query, SelectionMode mode)
    {
        return mode switch
        {
            SelectionMode.Vertex => PickVertex(query),
            SelectionMode.Edge => PickEdge(query),
            SelectionMode.Face => PickFace(query.Ray),
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Component picking requires vertex, edge, or face selection mode."
            ),
        };
    }

    public ComponentHitResult? PickVertex(ComponentPickQuery query)
    {
        if (!RayGeometry.TryGetUnitDirection(query.Ray, out Vector3 direction))
        {
            return null;
        }

        float radiusPixels = ComponentSelectionMetrics.GetPickRadiusPixels(
            SelectionMode.Vertex
        );

        if (
            PickComponentFace(query, radiusPixels, out Guid meshId, out FaceID face)
            is not { } entry
        )
        {
            return null;
        }

        ComponentHitResult? closest = null;
        float closestScreenDistanceSquared = float.PositiveInfinity;
        foreach (HalfEdgeID halfEdge in entry.Mesh.HalfEdges(face))
        {
            VertexID vertex = entry.Mesh.GetOrigin(halfEdge);
            Vector3 center = entry.Transform * entry.Mesh.GetVertexPosition(vertex);
            if (query.Camera.IsPositionBehind(center))
            {
                continue;
            }

            float screenDistanceSquared = query
                .Camera.UnprojectPosition(center)
                .DistanceSquaredTo(query.ScreenPosition);
            if (screenDistanceSquared > radiusPixels * radiusPixels)
            {
                continue;
            }

            float distance = Mathf.Max(
                0f,
                direction.Dot(center - query.Ray.Origin)
            );
            if (!IsBetterCandidate(
                    screenDistanceSquared,
                    distance,
                    closestScreenDistanceSquared,
                    closest
                ))
            {
                continue;
            }

            Vector3 position = query.Ray.Origin + direction * distance;
            Vector3 normal = (position - center).Normalized();
            if (normal.IsZeroApprox())
            {
                normal = -direction;
            }
            closest = new ComponentHitResult(
                meshId,
                vertex.Value,
                position,
                normal,
                distance
            );
            closestScreenDistanceSquared = screenDistanceSquared;
        }

        return closest;
    }

    public ComponentHitResult? PickEdge(ComponentPickQuery query)
    {
        if (!RayGeometry.TryGetUnitDirection(query.Ray, out Vector3 direction))
        {
            return null;
        }

        float radiusPixels = ComponentSelectionMetrics.GetPickRadiusPixels(
            SelectionMode.Edge
        );

        if (
            PickComponentFace(query, radiusPixels, out Guid meshId, out FaceID face)
            is not { } entry
        )
        {
            return null;
        }

        ComponentHitResult? closest = null;
        float closestScreenDistanceSquared = float.PositiveInfinity;
        foreach (HalfEdgeID halfEdge in entry.Mesh.HalfEdges(face))
        {
            MeshEdge edge = entry.Mesh.GetEdge(halfEdge);
            (VertexID firstVertex, VertexID secondVertex) = entry.Mesh.GetVertices(edge);
            Vector3 first = entry.Transform * entry.Mesh.GetVertexPosition(firstVertex);
            Vector3 second = entry.Transform * entry.Mesh.GetVertexPosition(secondVertex);
            if (
                query.Camera.IsPositionBehind(first)
                || query.Camera.IsPositionBehind(second)
            )
            {
                continue;
            }

            Vector2 firstScreen = query.Camera.UnprojectPosition(first);
            Vector2 secondScreen = query.Camera.UnprojectPosition(second);
            Vector2 closestScreenPoint = Geometry2D.GetClosestPointToSegment(
                query.ScreenPosition,
                firstScreen,
                secondScreen
            );
            float screenDistanceSquared = query.ScreenPosition.DistanceSquaredTo(
                closestScreenPoint
            );
            if (screenDistanceSquared > radiusPixels * radiusPixels)
            {
                continue;
            }

            RaySegmentClosestPoints? closestPointsResult =
                RayGeometry.ClosestRaySegment(query.Ray, first, second);
            Debug.Assert(closestPointsResult.HasValue);
            RaySegmentClosestPoints closestPoints =
                closestPointsResult.GetValueOrDefault();
            float distance = closestPoints.RayDistance;
            if (!IsBetterCandidate(
                    screenDistanceSquared,
                    distance,
                    closestScreenDistanceSquared,
                    closest
                ))
            {
                continue;
            }

            Vector3 normal = (
                closestPoints.RayPoint - closestPoints.SegmentPoint
            ).Normalized();
            if (normal.IsZeroApprox())
            {
                normal = -direction;
            }
            closest = new ComponentHitResult(
                meshId,
                edge.Id,
                closestPoints.RayPoint,
                normal,
                distance
            );
            closestScreenDistanceSquared = screenDistanceSquared;
        }

        return closest;
    }

    public ComponentHitResult? PickFace(Ray ray)
    {
        if (PickObject(ray) is not { } hit)
        {
            return null;
        }

        PickingEntry entry = _entries[hit.MeshId];
        Debug.Assert(hit.FaceIndex >= 0 && hit.FaceIndex < entry.FaceIds.Length);

        return new ComponentHitResult(
            hit.MeshId,
            entry.FaceIds[hit.FaceIndex],
            hit.Position,
            hit.Normal,
            hit.Distance
        );
    }

    private PickingEntry? PickComponentFace(
        ComponentPickQuery query,
        float radiusPixels,
        out Guid meshId,
        out FaceID face
    )
    {
        meshId = default;
        face = default;
        if (_apertureCast.Cast(query, radiusPixels) is not { } hit)
        {
            return null;
        }

        if (!_colliderMeshIds.TryGetValue(hit.ColliderId, out meshId))
        {
            return null;
        }

        PickingEntry entry = _entries[meshId];
        int faceIndex = hit.FaceIndex;
        Debug.Assert(faceIndex >= 0 && faceIndex < entry.FaceIds.Length);
        face = new FaceID(entry.FaceIds[faceIndex]);
        return entry;
    }

    private static bool IsBetterCandidate(
        float screenDistanceSquared,
        float distance,
        float closestScreenDistanceSquared,
        ComponentHitResult? closest
    )
    {
        return screenDistanceSquared < closestScreenDistanceSquared
            || (
                Mathf.IsEqualApprox(screenDistanceSquared, closestScreenDistanceSquared)
                && (!closest.HasValue || distance < closest.Value.Distance)
            );
    }

    private void ClearEntries()
    {
        foreach (PickingEntry entry in _entries.Values)
        {
            entry.Dispose();
        }

        _entries.Clear();
        _colliderMeshIds.Clear();
    }

    private sealed class PickingEntry : IDisposable
    {
        public StaticBody3D Body { get; }
        public CollisionShape3D CollisionShape { get; }
        public ConcavePolygonShape3D Shape { get; }
        public Transform3D Transform => Body.GlobalTransform;
        public HalfEdgeMesh Mesh { get; private set; }
        public ulong[] FaceIds { get; private set; } = [];

        public PickingEntry(Guid id, Node3D pickingRoot, Transform3D transform, HalfEdgeMesh mesh)
        {
            Mesh = mesh;
            Shape = new ConcavePolygonShape3D();
            CollisionShape = new CollisionShape3D { Shape = Shape };
            Body = new StaticBody3D
            {
                Name = $"Mesh_{id:N}",
                CollisionLayer = PickingCollisionLayer,
                CollisionMask = 0,
                Transform = transform,
            };
            Body.AddChild(CollisionShape);
            pickingRoot.AddChild(Body);
        }

        public void UpdateGeometry(HalfEdgeMesh mesh, TriangulatedMesh triangulated)
        {
            Mesh = mesh;
            FaceIds = triangulated.TriangleFaceIds;
        }

        public void Dispose()
        {
            CollisionShape.Shape = null;
            Body.Free();
            Shape.Dispose();
        }
    }
}
