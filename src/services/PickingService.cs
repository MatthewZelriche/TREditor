using Godot;

public readonly record struct HitResult(Vector3 Position, Vector3 Normal, float Distance);

class PickingService
{
    public HitResult? PickObject(Ray ray)
    {
        if (Mathf.IsZeroApprox(ray.Direction.Y))
        {
            return null;
        }

        float rayDistance = -ray.Origin.Y / ray.Direction.Y;
        if (rayDistance < 0f)
        {
            return null;
        }

        Vector3 position = ray.Origin + ray.Direction * rayDistance;
        return new HitResult(position, Vector3.Up, position.DistanceTo(ray.Origin));
    }
}
