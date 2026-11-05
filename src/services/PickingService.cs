using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

public readonly record struct HitResult(Vector3 Position, Vector3 Normal, float Distance);

public readonly record struct ObjectHitResult(
    Guid MeshId,
    Vector3 Position,
    Vector3 Normal,
    float Distance
);

class PickingService : IDisposable
{
    private const uint PickingCollisionLayer = 1u << 31;
    private const float RayLength = 100_000f;

    private readonly Node3D _worldRoot;
    private readonly Node3D _pickingRoot;
    private readonly Dictionary<Guid, PickingEntry> _entries = [];
    private readonly Dictionary<ulong, Guid> _colliderMeshIds = [];
    private Document _document;
    private bool _disposed;

    public PickingService(Node3D worldRoot, Document document)
    {
        ArgumentNullException.ThrowIfNull(worldRoot);
        ArgumentNullException.ThrowIfNull(document);

        _worldRoot = worldRoot;
        _document = document;
        _document.MeshChanged += OnMeshChanged;
        _pickingRoot = new Node3D { Name = "Picking" };
        _worldRoot.AddChild(_pickingRoot);
        BuildDocument();
    }

    public void SetDocument(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (ReferenceEquals(_document, document))
        {
            return;
        }

        _document.MeshChanged -= OnMeshChanged;
        ClearEntries();
        _document = document;
        _document.MeshChanged += OnMeshChanged;
        BuildDocument();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _document.MeshChanged -= OnMeshChanged;
        ClearEntries();
        _pickingRoot.Free();
    }

    public ObjectHitResult? PickObject(Ray ray)
    {
        if (ray.Direction.IsZeroApprox())
        {
            return null;
        }

        Vector3 destination = ray.Origin + ray.Direction.Normalized() * RayLength;
        using PhysicsRayQueryParameters3D query = PhysicsRayQueryParameters3D.Create(
            ray.Origin,
            destination,
            PickingCollisionLayer
        );
        query.CollideWithBodies = true;
        query.CollideWithAreas = false;

        Godot.Collections.Dictionary result = _worldRoot
            .GetWorld3D()
            .DirectSpaceState.IntersectRay(query);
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
            position.DistanceTo(ray.Origin)
        );
    }

    // Intersects a ray with an infinite plane defined by a position and normal.
    public static HitResult? IntersectRayPlane(
        Ray ray,
        Vector3 planePosition,
        Vector3 planeNormal
    )
    {
        float normalLengthSquared = planeNormal.LengthSquared();
        if (Mathf.IsZeroApprox(normalLengthSquared))
        {
            return null;
        }

        Vector3 normal = planeNormal / Mathf.Sqrt(normalLengthSquared);
        float denominator = normal.Dot(ray.Direction);
        if (Mathf.IsZeroApprox(denominator))
        {
            return null;
        }

        float rayDistance = normal.Dot(planePosition - ray.Origin) / denominator;
        if (rayDistance < 0f)
        {
            return null;
        }

        Vector3 position = ray.Origin + ray.Direction * rayDistance;
        return new HitResult(position, normal, position.DistanceTo(ray.Origin));
    }

    private void BuildDocument()
    {
        foreach ((Guid id, DocumentMesh mesh) in _document.GetMeshes())
        {
            AddEntry(id, mesh);
        }
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        switch (change.Kind)
        {
            case DocumentMeshChangeKind.Added:
                AddEntry(change.MeshId, _document.GetDocumentMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Removed:
                RemoveEntry(change.MeshId);
                break;
            case DocumentMeshChangeKind.Geometry:
                UpdateGeometry(change.MeshId, _document.GetMesh(change.MeshId));
                break;
            case DocumentMeshChangeKind.Transform:
                _entries[change.MeshId].Body.Transform = _document.GetMeshTransform(
                    change.MeshId
                );
                break;
        }
    }

    private void AddEntry(Guid id, DocumentMesh mesh)
    {
        PickingEntry entry = new(id, _pickingRoot, mesh.Transform);
        _entries.Add(id, entry);
        _colliderMeshIds.Add(entry.Body.GetInstanceId(), id);
        UpdateGeometry(id, mesh.Mesh);
    }

    private void RemoveEntry(Guid id)
    {
        PickingEntry entry = _entries[id];
        _colliderMeshIds.Remove(entry.Body.GetInstanceId());
        _entries.Remove(id);
        entry.Dispose();
    }

    private void UpdateGeometry(Guid id, HalfEdgeMesh mesh)
    {
        // TODO: Rendering and picking currently triangulate independently on geometry changes.
        // Consider having Document triangulate once and include the result in DocumentMeshChange.
        TriangulatedMesh triangulated = mesh.Triangulate();
        Vector3[] collisionFaces = new Vector3[triangulated.Indices.Length];
        for (int index = 0; index < triangulated.Indices.Length; index++)
        {
            collisionFaces[index] = triangulated.Vertices[triangulated.Indices[index]];
        }

        _entries[id].Shape.Data = collisionFaces;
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

        public PickingEntry(Guid id, Node3D pickingRoot, Transform3D transform)
        {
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

        public void Dispose()
        {
            CollisionShape.Shape = null;
            Body.Free();
            Shape.Dispose();
        }
    }
}
