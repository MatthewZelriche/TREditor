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
    private const float RayLength = 100_000f;
    private const float DefaultVertexRadius = 0.1f;
    private const float DefaultEdgeRadius = 0.075f;

    private readonly Node3D _worldRoot;
    private readonly Node3D _pickingRoot;
    private readonly SphereShape3D _componentPickShape;
    private readonly ShapeCast3D _componentShapeCast;
    private readonly Dictionary<Guid, PickingEntry> _entries = [];
    private readonly Dictionary<ulong, Guid> _colliderMeshIds = [];
    private bool _disposed;

    public PickingService(Node3D worldRoot)
    {
        ArgumentNullException.ThrowIfNull(worldRoot);

        _worldRoot = worldRoot;
        _pickingRoot = new Node3D { Name = "Picking" };
        _worldRoot.AddChild(_pickingRoot);

        _componentPickShape = new SphereShape3D { Radius = DefaultVertexRadius };
        _componentShapeCast = new ShapeCast3D
        {
            Name = "ComponentShapeCast",
            Shape = _componentPickShape,
            CollisionMask = PickingCollisionLayer,
            CollideWithBodies = true,
            CollideWithAreas = false,
            Enabled = false,
            MaxResults = 1,
        };
        _pickingRoot.AddChild(_componentShapeCast);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearEntries();
        _componentShapeCast.Shape = null;
        _componentShapeCast.Free();
        _componentPickShape.Dispose();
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
        if (!TryNormalizeRay(ray, out Vector3 direction))
        {
            return null;
        }

        Vector3 destination = ray.Origin + direction * RayLength;
        Godot.Collections.Dictionary result = IntersectPickingRay(ray.Origin, destination);
        if (result.Count == 0)
        {
            return null;
        }

        ulong colliderId = result["collider_id"].AsUInt64();
        if (!_colliderMeshIds.TryGetValue(colliderId, out Guid meshId))
        {
            return null;
        }

        Vector3 position = result["position"].AsVector3();
        return new ObjectHitResult(
            meshId,
            position,
            result["normal"].AsVector3(),
            position.DistanceTo(ray.Origin),
            checked((int)result["face_index"].AsInt64())
        );
    }

    public ComponentHitResult? PickComponent(Ray ray, SelectionMode mode)
    {
        return mode switch
        {
            SelectionMode.Vertex => PickVertex(ray),
            SelectionMode.Edge => PickEdge(ray),
            SelectionMode.Face => PickFace(ray),
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Component picking requires vertex, edge, or face selection mode."
            ),
        };
    }

    public ComponentHitResult? PickVertex(Ray ray, float radius = DefaultVertexRadius)
    {
        if (!TryNormalizeRay(ray, out Vector3 direction))
        {
            return null;
        }
        ValidateRadius(radius);

        if (
            PickComponentFace(ray, direction, radius, out Guid meshId, out FaceID face)
            is not { } entry
        )
        {
            return null;
        }

        ComponentHitResult? closest = null;
        foreach (HalfEdgeID halfEdge in entry.Mesh.HalfEdges(face))
        {
            VertexID vertex = entry.Mesh.GetOrigin(halfEdge);
            Vector3 center = entry.Transform * entry.Mesh.GetVertexPosition(vertex);
            if (
                RayGeometry.IntersectUnitRaySphere(ray.Origin, direction, center, radius)
                    is not { } distance
                || !IsCloser(distance, closest)
            )
            {
                continue;
            }

            Vector3 position = ray.Origin + direction * distance;
            closest = new ComponentHitResult(
                meshId,
                vertex.Value,
                position,
                (position - center).Normalized(),
                distance
            );
        }

        return closest;
    }

    public ComponentHitResult? PickEdge(Ray ray, float radius = DefaultEdgeRadius)
    {
        if (!TryNormalizeRay(ray, out Vector3 direction))
        {
            return null;
        }
        ValidateRadius(radius);

        if (
            PickComponentFace(ray, direction, radius, out Guid meshId, out FaceID face)
            is not { } entry
        )
        {
            return null;
        }

        ComponentHitResult? closest = null;
        foreach (HalfEdgeID halfEdge in entry.Mesh.HalfEdges(face))
        {
            MeshEdge edge = entry.Mesh.GetEdge(halfEdge);
            (VertexID firstVertex, VertexID secondVertex) = entry.Mesh.GetVertices(edge);
            Vector3 first = entry.Transform * entry.Mesh.GetVertexPosition(firstVertex);
            Vector3 second = entry.Transform * entry.Mesh.GetVertexPosition(secondVertex);
            if (
                RayGeometry.IntersectUnitRayCapsule(ray.Origin, direction, first, second, radius)
                    is not { } distance
                || !IsCloser(distance, closest)
            )
            {
                continue;
            }

            Vector3 position = ray.Origin + direction * distance;
            Vector3 axisPoint = Geometry3D.GetClosestPointToSegment(position, first, second);
            closest = new ComponentHitResult(
                meshId,
                edge.Id,
                position,
                (position - axisPoint).Normalized(),
                distance
            );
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

    private static bool TryNormalizeRay(Ray ray, out Vector3 direction)
    {
        float lengthSquared = ray.Direction.LengthSquared();
        if (Mathf.IsZeroApprox(lengthSquared))
        {
            direction = default;
            return false;
        }

        direction = ray.Direction / Mathf.Sqrt(lengthSquared);
        return true;
    }

    private static void ValidateRadius(float radius)
    {
        if (!float.IsFinite(radius) || radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(radius),
                "Pick radius must be finite and positive."
            );
        }
    }

    private PickingEntry? PickComponentFace(
        Ray ray,
        Vector3 direction,
        float radius,
        out Guid meshId,
        out FaceID face
    )
    {
        meshId = default;
        face = default;
        _componentPickShape.Radius = radius;
        _componentShapeCast.GlobalTransform = new Transform3D(Basis.Identity, ray.Origin);
        _componentShapeCast.TargetPosition = direction * RayLength;
        _componentShapeCast.ForceShapecastUpdate();

        GodotObject? collider = _componentShapeCast.GetCollider(0);
        if (collider is null || !_colliderMeshIds.TryGetValue(collider.GetInstanceId(), out meshId))
        {
            return null;
        }

        PickingEntry entry = _entries[meshId];
        float shapeDistance =
            _componentShapeCast.GetClosestCollisionUnsafeFraction() * RayLength;
        if (
            PickObject(ray) is { } objectHit
            && objectHit.MeshId == meshId
            && objectHit.Distance >= shapeDistance - radius
            && objectHit.Distance <= shapeDistance + radius * 2f
        )
        {
            Debug.Assert(
                objectHit.FaceIndex >= 0 && objectHit.FaceIndex < entry.FaceIds.Length
            );
            face = new FaceID(entry.FaceIds[objectHit.FaceIndex]);
            return entry;
        }

        Vector3 collisionPoint = _componentShapeCast.GetCollisionPoint(0);
        Vector3 collisionNormal = _componentShapeCast.GetCollisionNormal(0);
        float bias = radius * 0.01f;
        float depth = radius * 0.25f;
        Vector3 facePoint = collisionPoint + direction * bias;
        Godot.Collections.Dictionary result = IntersectPickingRay(
            facePoint + collisionNormal * depth,
            facePoint - collisionNormal * depth
        );
        if (
            result.Count == 0
            || result["collider_id"].AsUInt64() != collider.GetInstanceId()
        )
        {
            meshId = default;
            return null;
        }

        int faceIndex = checked((int)result["face_index"].AsInt64());
        Debug.Assert(faceIndex >= 0 && faceIndex < entry.FaceIds.Length);
        face = new FaceID(entry.FaceIds[faceIndex]);
        return entry;
    }

    private Godot.Collections.Dictionary IntersectPickingRay(
        Vector3 origin,
        Vector3 destination
    )
    {
        using PhysicsRayQueryParameters3D query = PhysicsRayQueryParameters3D.Create(
            origin,
            destination,
            PickingCollisionLayer
        );
        query.CollideWithBodies = true;
        query.CollideWithAreas = false;
        return _worldRoot.GetWorld3D().DirectSpaceState.IntersectRay(query);
    }

    private static bool IsCloser(float distance, ComponentHitResult? closest)
    {
        return !closest.HasValue || distance < closest.GetValueOrDefault().Distance;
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

        public PickingEntry(
            Guid id,
            Node3D pickingRoot,
            Transform3D transform,
            HalfEdgeMesh mesh
        )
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
