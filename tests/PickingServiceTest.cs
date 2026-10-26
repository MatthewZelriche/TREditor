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
}
