using Godot;

namespace TREditor.Utils;

public readonly record struct HitResult(Vector3 Position, Vector3 Normal, float Distance);

public readonly record struct RaySegmentClosestPoints(
    float RayDistance,
    Vector3 RayPoint,
    Vector3 SegmentPoint
);

internal static class RayGeometry
{
    public static bool TryGetUnitDirection(Ray ray, out Vector3 direction)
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

    public static RaySegmentClosestPoints? ClosestRaySegment(
        Ray ray,
        Vector3 first,
        Vector3 second
    )
    {
        if (!TryGetUnitDirection(ray, out Vector3 direction))
        {
            return null;
        }

        Vector3 axis = second - first;
        float axisLengthSquared = axis.LengthSquared();
        if (Mathf.IsZeroApprox(axisLengthSquared))
        {
            float distance = Mathf.Max(0f, direction.Dot(first - ray.Origin));
            return new RaySegmentClosestPoints(
                distance,
                ray.Origin + direction * distance,
                first
            );
        }

        Vector3 offset = ray.Origin - first;
        float rayAxis = direction.Dot(axis);
        float rayOffset = direction.Dot(offset);
        float axisOffset = axis.Dot(offset);
        float denominator = axisLengthSquared - rayAxis * rayAxis;
        float segmentPosition = Mathf.IsZeroApprox(denominator)
            ? axisOffset / axisLengthSquared
            : (axisOffset - rayAxis * rayOffset) / denominator;
        segmentPosition = Mathf.Clamp(segmentPosition, 0f, 1f);
        float rayDistance = Mathf.Max(0f, rayAxis * segmentPosition - rayOffset);
        if (Mathf.IsZeroApprox(rayDistance))
        {
            segmentPosition = Mathf.Clamp(axisOffset / axisLengthSquared, 0f, 1f);
        }

        return new RaySegmentClosestPoints(
            rayDistance,
            ray.Origin + direction * rayDistance,
            first + axis * segmentPosition
        );
    }
}
