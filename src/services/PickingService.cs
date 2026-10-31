using Godot;

public readonly record struct HitResult(Vector3 Position, Vector3 Normal, float Distance);

class PickingService
{
    public HitResult? PickObject(Ray ray)
    {
        return IntersectRayPlane(ray, Vector3.Zero, Vector3.Up);
    }

    // Intersects a ray with an infinite plane defined by a position and normal.
    public HitResult? IntersectRayPlane(Ray ray, Vector3 planePosition, Vector3 planeNormal)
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
}
