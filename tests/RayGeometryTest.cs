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
    public void FindsClosestPointsInsideSegment()
    {
        RaySegmentClosestPoints? result = RayGeometry.ClosestRaySegment(
            new Ray(Vector3.Zero, Vector3.Right * 2f),
            new Vector3(2f, -1f, 1f),
            new Vector3(2f, 1f, 1f)
        );

        AssertThat(result.HasValue).IsTrue();
        RaySegmentClosestPoints points = result.GetValueOrDefault();
        AssertThat(points.RayDistance).IsEqual(2f);
        AssertThat(points.RayPoint).IsEqual(new Vector3(2f, 0f, 0f));
        AssertThat(points.SegmentPoint).IsEqual(new Vector3(2f, 0f, 1f));
    }

    [TestCase]
    public void ClampsClosestPointToSegmentEndpoint()
    {
        RaySegmentClosestPoints points = RayGeometry
            .ClosestRaySegment(
                new Ray(Vector3.Zero, Vector3.Right),
                new Vector3(2f, 1f, 0f),
                new Vector3(2f, 2f, 0f)
            )
            .GetValueOrDefault();

        AssertThat(points.RayDistance).IsEqual(2f);
        AssertThat(points.RayPoint).IsEqual(new Vector3(2f, 0f, 0f));
        AssertThat(points.SegmentPoint).IsEqual(new Vector3(2f, 1f, 0f));
    }

    [TestCase]
    public void FindsClosestPointsForParallelRayAndSegment()
    {
        RaySegmentClosestPoints points = RayGeometry
            .ClosestRaySegment(
                new Ray(Vector3.Zero, Vector3.Right),
                new Vector3(2f, 1f, 0f),
                new Vector3(4f, 1f, 0f)
            )
            .GetValueOrDefault();

        AssertThat(points.RayDistance).IsEqual(2f);
        AssertThat(points.RayPoint).IsEqual(new Vector3(2f, 0f, 0f));
        AssertThat(points.SegmentPoint).IsEqual(new Vector3(2f, 1f, 0f));
    }

    [TestCase]
    public void TreatsDegenerateSegmentAsPoint()
    {
        Vector3 segmentPoint = new(3f, 1f, 0f);
        RaySegmentClosestPoints points = RayGeometry
            .ClosestRaySegment(
                new Ray(Vector3.Zero, Vector3.Right),
                segmentPoint,
                segmentPoint
            )
            .GetValueOrDefault();

        AssertThat(points.RayDistance).IsEqual(3f);
        AssertThat(points.RayPoint).IsEqual(new Vector3(3f, 0f, 0f));
        AssertThat(points.SegmentPoint).IsEqual(segmentPoint);
    }

    [TestCase]
    public void ClampsClosestPointToRayOriginWhenSegmentIsBehindRay()
    {
        RaySegmentClosestPoints points = RayGeometry
            .ClosestRaySegment(
                new Ray(Vector3.Zero, Vector3.Right),
                new Vector3(-2f, -1f, 0f),
                new Vector3(-2f, 1f, 0f)
            )
            .GetValueOrDefault();

        AssertThat(points.RayDistance).IsEqual(0f);
        AssertThat(points.RayPoint).IsEqual(Vector3.Zero);
        AssertThat(points.SegmentPoint).IsEqual(new Vector3(-2f, 0f, 0f));
    }

    [TestCase]
    public void RejectsZeroLengthRayForClosestSegmentPoints()
    {
        AssertThat(
                RayGeometry
                    .ClosestRaySegment(
                        new Ray(Vector3.Zero, Vector3.Zero),
                        Vector3.Zero,
                        Vector3.One
                    )
                    .HasValue
            )
            .IsFalse();
    }
}
