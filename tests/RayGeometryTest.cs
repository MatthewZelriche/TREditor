using Godot;
using GdUnit4;
using TREditor.Utils;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class RayGeometryTest
{
    [TestCase]
    public void HitsOriginPlane()
    {
        Ray ray = new(new Vector3(2f, 3f, -4f), new Vector3(0f, -2f, 0f));

        HitResult? result = RayGeometry.IntersectRayPlane(
            ray,
            Vector3.Zero,
            Vector3.Up
        );

        AssertThat(result.HasValue).IsTrue();
        HitResult hit = result.GetValueOrDefault();
        AssertThat(hit.Position).IsEqual(new Vector3(2f, 0f, -4f));
        AssertThat(hit.Normal).IsEqual(Vector3.Up);
        AssertThat(hit.Distance).IsEqual(3f);
    }

    [TestCase]
    public void MissesPlaneWhenRayIsParallel()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Forward);

        AssertThat(
                RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
    }

    [TestCase]
    public void MissesPlaneWhenItIsBehindRay()
    {
        Ray ray = new(new Vector3(0f, 1f, 0f), Vector3.Up);

        AssertThat(
                RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
    }

    [TestCase]
    public void IntersectsArbitraryInfinitePlane()
    {
        Ray ray = new(new Vector3(1f, 2f, 3f), new Vector3(1f, -1f, 0f));

        HitResult? result = RayGeometry.IntersectRayPlane(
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
                RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up).HasValue
            )
            .IsFalse();
        AssertThat(
                RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Zero).HasValue
            )
            .IsFalse();
    }

    [TestCase]
    public void IntersectsSphereAtNearestSurface()
    {
        float? distance = RayGeometry.IntersectUnitRaySphere(
            new Vector3(0f, 0f, 2f),
            Vector3.Forward,
            Vector3.Zero,
            0.5f
        );

        AssertThat(distance.HasValue).IsTrue();
        AssertThat(distance.GetValueOrDefault()).IsEqual(1.5f);
    }

    [TestCase]
    public void IntersectsSphereFromInside()
    {
        float? distance = RayGeometry.IntersectUnitRaySphere(
            Vector3.Zero,
            Vector3.Right,
            Vector3.Zero,
            0.5f
        );

        AssertThat(distance.HasValue).IsTrue();
        AssertThat(distance.GetValueOrDefault()).IsEqual(0.5f);
    }

    [TestCase]
    public void MissesSphereBehindRay()
    {
        float? distance = RayGeometry.IntersectUnitRaySphere(
            new Vector3(0f, 0f, 2f),
            Vector3.Back,
            Vector3.Zero,
            0.5f
        );

        AssertThat(distance.HasValue).IsFalse();
    }

    [TestCase]
    public void IntersectsCapsuleBody()
    {
        float? distance = RayGeometry.IntersectUnitRayCapsule(
            new Vector3(2f, 0f, 0f),
            Vector3.Left,
            new Vector3(0f, -1f, 0f),
            new Vector3(0f, 1f, 0f),
            0.5f
        );

        AssertThat(distance.HasValue).IsTrue();
        AssertThat(distance.GetValueOrDefault()).IsEqual(1.5f);
    }

    [TestCase]
    public void IntersectsCapsuleEndCap()
    {
        float? distance = RayGeometry.IntersectUnitRayCapsule(
            new Vector3(0f, 2f, 0f),
            Vector3.Down,
            new Vector3(0f, -1f, 0f),
            new Vector3(0f, 1f, 0f),
            0.5f
        );

        AssertThat(distance.HasValue).IsTrue();
        AssertThat(distance.GetValueOrDefault()).IsEqual(0.5f);
    }
}
