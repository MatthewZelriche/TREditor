using System;
using Godot;
using TREditor.Utils;

internal readonly record struct ScreenSpaceCastHit(
    ulong ColliderId,
    Vector3 Position,
    Vector3 Normal,
    float Distance,
    int FaceIndex
);

// Approximates a screen-space picking volume as "a cone around the ray—not a
// fixed-radius capsule." Perspective rays spread apart with distance while
// orthographic rays remain parallel, so the sampled volume keeps a constant
// pixel radius in either projection mode. The cone or cylinder boundary is
// approximated with a fixed number of rays rather than a continuous shape.
internal sealed class ScreenSpaceApertureCast3D : IDisposable
{
    private const float RayLength = 100_000f;
    private const int PerimeterRayCount = 16;

    private readonly Node3D _worldRoot;
    private readonly PhysicsRayQueryParameters3D _rayQuery;
    private bool _disposed;

    public ScreenSpaceApertureCast3D(Node3D worldRoot, uint collisionMask)
    {
        ArgumentNullException.ThrowIfNull(worldRoot);

        _worldRoot = worldRoot;
        _rayQuery = PhysicsRayQueryParameters3D.Create(
            Vector3.Zero,
            Vector3.Zero,
            collisionMask
        );
        _rayQuery.CollideWithBodies = true;
        _rayQuery.CollideWithAreas = false;
    }

    public ScreenSpaceCastHit? Cast(
        ComponentPickQuery query,
        float radiusPixels
    )
    {
        if (!float.IsFinite(radiusPixels) || radiusPixels <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(radiusPixels),
                "Screen-space cast radius must be finite and positive."
            );
        }

        ScreenSpaceCastHit? closest = CastRay(query.Ray);
        float closestDepth = closest is { } centerHit
            ? GetCameraDepth(query.Camera, centerHit.Position)
            : float.PositiveInfinity;
        for (int index = 0; index < PerimeterRayCount; index++)
        {
            float angle = Mathf.Tau * index / PerimeterRayCount;
            Vector2 screenPosition =
                query.ScreenPosition
                + Vector2.FromAngle(angle) * radiusPixels;
            Ray ray = new(
                query.Camera.ProjectRayOrigin(screenPosition),
                query.Camera.ProjectRayNormal(screenPosition)
            );
            if (CastRay(ray) is not { } hit)
            {
                continue;
            }

            float depth = GetCameraDepth(query.Camera, hit.Position);
            if (depth >= closestDepth)
            {
                continue;
            }

            closest = hit;
            closestDepth = depth;
        }

        return closest;
    }

    public ScreenSpaceCastHit? CastRay(Ray ray)
    {
        if (!RayGeometry.TryGetUnitDirection(ray, out Vector3 direction))
        {
            return null;
        }

        _rayQuery.From = ray.Origin;
        _rayQuery.To = ray.Origin + direction * RayLength;
        Godot.Collections.Dictionary result = _worldRoot
            .GetWorld3D()
            .DirectSpaceState.IntersectRay(_rayQuery);
        if (result.Count == 0)
        {
            return null;
        }

        Vector3 position = result["position"].AsVector3();
        return new ScreenSpaceCastHit(
            result["collider_id"].AsUInt64(),
            position,
            result["normal"].AsVector3(),
            position.DistanceTo(ray.Origin),
            checked((int)result["face_index"].AsInt64())
        );
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _rayQuery.Dispose();
    }

    private static float GetCameraDepth(Camera3D camera, Vector3 position)
    {
        return -camera.ToLocal(position).Z;
    }
}
