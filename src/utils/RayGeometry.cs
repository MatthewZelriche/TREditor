using System.Diagnostics;
using Godot;

namespace TREditor.Utils;

public readonly record struct HitResult(Vector3 Position, Vector3 Normal, float Distance);

internal static class RayGeometry
{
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

    public static float? IntersectUnitRaySphere(
        Vector3 origin,
        Vector3 direction,
        Vector3 center,
        float radius
    )
    {
        Debug.Assert(direction.IsNormalized());

        Vector3 offset = origin - center;
        float projection = offset.Dot(direction);
        float discriminant = projection * projection - (offset.LengthSquared() - radius * radius);
        if (discriminant < 0f)
        {
            return null;
        }

        float root = Mathf.Sqrt(discriminant);
        float distance = -projection - root;
        if (distance < 0f)
        {
            distance = -projection + root;
        }
        return distance >= 0f ? distance : null;
    }

    public static float? IntersectUnitRayCapsule(
        Vector3 origin,
        Vector3 direction,
        Vector3 first,
        Vector3 second,
        float radius
    )
    {
        Debug.Assert(direction.IsNormalized());

        Vector3 axis = second - first;
        float axisLengthSquared = axis.LengthSquared();
        if (Mathf.IsZeroApprox(axisLengthSquared))
        {
            return IntersectUnitRaySphere(origin, direction, first, radius);
        }

        Vector3 offset = origin - first;
        float axisRay = axis.Dot(direction);
        float axisOffset = axis.Dot(offset);
        float rayOffset = direction.Dot(offset);
        float denominator = axisLengthSquared - axisRay * axisRay;
        float numerator = axisLengthSquared * rayOffset - axisOffset * axisRay;
        float constant =
            axisLengthSquared * (offset.LengthSquared() - radius * radius)
            - axisOffset * axisOffset;

        float? closest = null;
        float discriminant = numerator * numerator - denominator * constant;
        if (!Mathf.IsZeroApprox(denominator) && discriminant >= 0f)
        {
            float distance = (-numerator - Mathf.Sqrt(discriminant)) / denominator;
            float axisPosition = axisOffset + distance * axisRay;
            if (distance >= 0f && axisPosition >= 0f && axisPosition <= axisLengthSquared)
            {
                closest = distance;
            }
        }

        PickCloser(
            ref closest,
            IntersectUnitRaySphere(origin, direction, first, radius)
        );
        PickCloser(
            ref closest,
            IntersectUnitRaySphere(origin, direction, second, radius)
        );
        return closest;
    }

    private static void PickCloser(ref float? closest, float? candidate)
    {
        if (candidate.HasValue && (!closest.HasValue || candidate.Value < closest.Value))
        {
            closest = candidate;
        }
    }
}
