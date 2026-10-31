using Godot;
using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class PickingServiceTest
{
    private readonly PickingService _pickingService = new();

    [TestCase]
    public void HitsOriginPlane()
    {
        Ray ray = new(new Vector3(2f, 3f, -4f), new Vector3(0f, -2f, 0f));

        HitResult? result = _pickingService.PickObject(ray);

        AssertThat(result.HasValue).IsTrue();
        HitResult hit = result.GetValueOrDefault();
        AssertThat(hit.Position).IsEqual(new Vector3(2f, 0f, -4f));
        AssertThat(hit.Normal).IsEqual(Vector3.Up);
        AssertThat(hit.Distance).IsEqual(3f);
    }

    [TestCase]
    public void MissesWhenRayIsParallelToOriginPlane()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Forward);

        AssertThat(_pickingService.PickObject(ray).HasValue).IsFalse();
    }

    [TestCase]
    public void MissesWhenOriginPlaneIsBehindRay()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Up);

        AssertThat(_pickingService.PickObject(ray).HasValue).IsFalse();
    }

    [TestCase]
    public void IntersectsArbitraryInfinitePlane()
    {
        Ray ray = new(new Vector3(1f, 2f, 3f), new Vector3(1f, -1f, 0f));

        HitResult? result = _pickingService.IntersectRayPlane(
            ray,
            new Vector3(0f, -2f, 0f),
            new Vector3(0f, 2f, 0f)
        );

        AssertThat(result.HasValue).IsTrue();
        HitResult hit = result.GetValueOrDefault();
        AssertThat(hit.Position).IsEqual(new Vector3(5f, -2f, 3f));
        AssertThat(hit.Normal).IsEqual(Vector3.Up);
        AssertThat(Mathf.IsEqualApprox(hit.Distance, Mathf.Sqrt(32f))).IsTrue();
    }

    [TestCase]
    public void RejectsParallelRayOrInvalidPlaneNormal()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Right);

        AssertThat(
                _pickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
        AssertThat(
                _pickingService.IntersectRayPlane(ray, Vector3.Zero, Vector3.Zero).HasValue
            )
            .IsFalse();
    }
}
