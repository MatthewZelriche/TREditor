using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class BevelTest
{
    [TestCase(1, 1f)]
    [TestCase(2, 1f)]
    [TestCase(4, 1f)]
    [TestCase(12, 1f)]
    [TestCase(12, 0.5f)]
    public void BevelSurfacesInheritTheirSourceFaceMaterials(int edgeCount, float shape)
    {
        using HalfEdgeMesh mesh = CreateBox();
        Dictionary<uint, (Vector3 Origin, Vector3 Normal)> sourcePlanes = [];
        foreach (FaceID face in mesh.Faces())
        {
            uint materialId = (uint)sourcePlanes.Count + 1;
            mesh.SetFaceMaterialId(face, materialId);
            sourcePlanes.Add(
                materialId,
                (FacePositions(mesh, face)[0], mesh.GetFaceAreaNormal(face).Normalized())
            );
        }

        ulong[] selected = edgeCount switch
        {
            1 => [FindEdge(mesh, 0, 1).Id],
            2 => [FindEdge(mesh, 0, 1).Id, FindEdge(mesh, 1, 2).Id],
            4 =>
            [
                FindEdge(mesh, 2, 3).Id,
                FindEdge(mesh, 3, 7).Id,
                FindEdge(mesh, 7, 6).Id,
                FindEdge(mesh, 6, 2).Id,
            ],
            _ => EdgeIds(mesh),
        };
        Dictionary<ulong, (uint First, uint Second)> selectedMaterials = [];
        foreach (ulong id in selected)
        {
            MeshEdge edge = mesh.GetEdge(new HalfEdgeID(id));
            selectedMaterials.Add(
                id,
                (
                    mesh.GetFaceMaterialId(mesh.GetFace(edge.First)),
                    mesh.GetFaceMaterialId(mesh.GetFace(edge.Second))
                )
            );
        }

        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.BevelEdges(selected, Basis.Identity, new(3, shape, 0.25f))).IsNull();
        HashSet<uint> usedMaterials = [];
        foreach (FaceID face in mesh.Faces())
        {
            uint materialId = mesh.GetFaceMaterialId(face);
            usedMaterials.Add(materialId);
            if (shape == 1f)
            {
                AssertThat(sourcePlanes.TryGetValue(materialId, out var plane)).IsTrue();
                foreach (Vector3 vertex in FacePositions(mesh, face))
                {
                    AssertThat(Mathf.IsZeroApprox((vertex - plane.Origin).Dot(plane.Normal)))
                        .IsTrue();
                }
            }
        }
        AssertThat(usedMaterials.SetEquals(sourcePlanes.Keys)).IsTrue();
        foreach ((ulong id, (uint first, uint second)) in selectedMaterials)
        {
            MeshEdge edge = mesh.GetEdge(new HalfEdgeID(id));
            AssertThat(mesh.GetFaceMaterialId(mesh.GetFace(edge.First)) == first).IsTrue();
            AssertThat(mesh.GetFaceMaterialId(mesh.GetFace(edge.Second)) == second).IsTrue();
        }
    }

    [TestCase]
    public void KeepsOuterRailsAtTheRequestedWorldDistanceForEveryShape()
    {
        using HalfEdgeMesh original = CreateBox();
        MeshEdge selected = FindEdge(original, 0, 1);
        var (first, second) = original.GetVertices(selected);
        Vector3 crease = original.GetVertexPosition(first);
        Basis basis = Basis.FromScale(new Vector3(1, 2, 3));
        Vector3 outerY = crease + new Vector3(0, 0.5f, 0);
        Vector3 outerZ = crease + new Vector3(0, 0, 1f / 3f);

        foreach (float shape in new[] { 0f, 0.5f, 1f })
        {
            using HalfEdgeMesh mesh = original.Copy();
            using MeshRecording recording = mesh.BeginRecording();
            AssertThat(mesh.BevelEdges([selected.Id], basis, new(2, shape, 1))).IsNull();
            AssertThat(mesh.FindTopologyError()).IsNull();
            AssertThat(mesh.VertexCount).IsEqual(16);
            AssertThat(mesh.FaceCount).IsEqual(10);

            MeshEdge retained = mesh.GetEdge(new HalfEdgeID(selected.Id));
            AssertThat(mesh.GetVertices(retained).Equals((first, second))).IsTrue();
            Vector3 expectedCenter = outerY.Lerp(outerZ, 0.5f).Lerp(crease, shape);
            AssertThat(mesh.GetVertexPosition(first).IsEqualApprox(expectedCenter)).IsTrue();
            Vector3[] positions = Enumerable
                .Range(8, 8)
                .Select(index => mesh.GetVertexPosition(mesh.GetVertexAt(index)))
                .ToArray();
            AssertThat(positions.Any(position => position.IsEqualApprox(outerY))).IsTrue();
            AssertThat(positions.Any(position => position.IsEqualApprox(outerZ))).IsTrue();
            AssertThat(mesh.Triangulate().TriangleFaceIds.Distinct().Count()).IsEqual(10);
        }
    }

    [TestCase]
    public void OppositeEdgesShareAValidFaceUntilTheirBevelsOverlap()
    {
        using HalfEdgeMesh mesh = CreateBox();
        ulong[] opposite = [FindEdge(mesh, 0, 1).Id, FindEdge(mesh, 4, 5).Id];
        byte[] original = mesh.Serialize();
        using HalfEdgeMesh unprobed = CreateBox();
        AssertThat(mesh.FindBevelWidthLimit(opposite, Basis.Identity, out float limit)).IsNull();
        AssertThat(limit is > 0.99f and < 1f).IsTrue();
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
        using (mesh.BeginRecording())
        using (unprobed.BeginRecording())
        {
            BevelOptions options = new(2, 0.5f, limit);
            AssertThat(mesh.BevelEdges(opposite, Basis.Identity, options)).IsNull();
            AssertThat(unprobed.BevelEdges(opposite, Basis.Identity, options)).IsNull();
            AssertThat(EdgeSignature(mesh).SequenceEqual(EdgeSignature(unprobed))).IsTrue();
            AssertThat(Faces(mesh).SetEquals(Faces(unprobed))).IsTrue();
            AssertThat(mesh.FaceCount).IsEqual(14);
            AssertThat(mesh.FindTopologyError()).IsNull();
        }
        using (mesh.BeginRecording())
        {
            AssertThat(mesh.BevelEdges(opposite, Basis.Identity, new(2, 0.5f, 1.25f)))
                .Contains("Reduce Width");
        }
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();

        using (mesh.BeginRecording())
        {
            ulong[] branch = [.. opposite, FindEdge(mesh, 0, 4).Id, FindEdge(mesh, 0, 3).Id];
            AssertThat(mesh.BevelEdges(branch, Basis.Identity, new(1, 0.5f, 0.1f))).IsNull();
            AssertValidBevel(mesh);
        }
        AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(32)]
    public void CubeJunctionsKeepTheirGridAndAnchorsDuringTheShapeSweep(int steps)
    {
        using HalfEdgeMesh original = CreateBox();
        ulong[] edges = EdgeIds(original);
        AssertThat(original.FindBevelWidthLimit(edges, Basis.Identity, out float limit)).IsNull();
        AssertThat(limit is > 0.99f and < 1f).IsTrue();

        const float width = 0.25f;
        Vector3 corner = original.GetVertexPosition(new VertexID(0));
        Vector3[] anchors =
        [
            corner + new Vector3(width, width, 0),
            corner + new Vector3(width, 0, width),
            corner + new Vector3(0, width, width),
        ];
        (ulong, VertexID, VertexID)[]? topology = null;
        byte[]? sharp = null;
        foreach (float shape in new[] { 1f, 0.75f, 0.5f, 0.25f, 0f, 1f })
        {
            using HalfEdgeMesh mesh = original.Copy();
            using MeshRecording recording = mesh.BeginRecording();
            ulong[] selection = sharp is null ? edges : edges.Reverse().ToArray();
            AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(steps, shape, width)))
                .IsNull();
            AssertValidBevel(mesh);
            AssertThat(mesh.FaceCount).IsEqual(6 + 24 * steps + 24 * steps * steps);
            AssertThat(edges.All(id => mesh.GetEdge(new HalfEdgeID(id)).Id == id)).IsTrue();
            foreach (MeshEdge edge in mesh.Edges())
            {
                AssertThat(mesh.GetFace(edge.First).IsValid && mesh.GetFace(edge.Second).IsValid)
                    .IsTrue();
            }
            var signature = EdgeSignature(mesh);
            topology ??= signature;
            AssertThat(signature.SequenceEqual(topology)).IsTrue();
            foreach (Vector3 anchor in anchors)
            {
                FindVertex(mesh, anchor);
            }

            var patch = Faces(mesh)
                .Where(face =>
                    FacePositions(mesh, face)
                        .All(point =>
                            (point - corner).Abs() is var delta
                            && delta[(int)delta.MaxAxisIndex()] <= width + 0.00001f
                        )
                )
                .ToArray();
            AssertThat(patch.Length).IsEqual(3 * steps * steps);
            foreach (FaceID face in patch)
            {
                Vector3[] points = FacePositions(mesh, face);
                AssertThat(points.Length).IsEqual(4);
                if (shape == 0f)
                {
                    AssertThat(
                            points.All(point =>
                                Mathf.IsEqualApprox((point - corner).Dot(Vector3.One), 2 * width)
                            )
                        )
                        .IsTrue();
                }
                if (shape == 1f)
                {
                    AssertThat(
                            points.All(point =>
                                (point - corner).Abs() is var delta
                                && Mathf.IsZeroApprox(delta[(int)delta.MinAxisIndex()])
                            )
                        )
                        .IsTrue();
                }
            }
            int centerDegree = 0;
            foreach (HalfEdgeID _ in mesh.HalfEdges(new VertexID(0)))
            {
                centerDegree++;
            }
            AssertThat(centerDegree).IsEqual(3);
            recording.Commit();
            if (shape == 1f)
            {
                for (int index = 0; index < mesh.VertexCount; index++)
                {
                    Vector3 p = mesh.GetVertexPosition(mesh.GetVertexAt(index)).Abs();
                    AssertThat(Mathf.IsEqualApprox(p[(int)p.MaxAxisIndex()], 1f)).IsTrue();
                }
                sharp ??= mesh.Serialize();
                AssertThat(mesh.Serialize().SequenceEqual(sharp)).IsTrue();
            }
            if (shape == 0.5f && steps == 2)
            {
                byte[] data = mesh.Serialize();
                using HalfEdgeMesh restored = HalfEdgeMesh.Deserialize(data);
                AssertThat(restored.Serialize().SequenceEqual(data)).IsTrue();
                AssertValidBevel(restored);
            }
        }

        byte[] before = original.Serialize();
        using (MeshRecording recording = original.BeginRecording())
        {
            AssertThat(original.BevelEdges(edges, Basis.Identity, new(steps, 0.5f, 1f)))
                .IsNotNull();
            recording.Commit();
            AssertThat(original.Serialize().SequenceEqual(before)).IsTrue();
        }
    }

    [TestCase(false, false, 3)]
    [TestCase(false, true, 2)]
    [TestCase(true, true, 1)]
    [TestCase(true, true, 32)]
    public void BevelsAsymmetricFansWithSelectedAndUnselectedSpokes(bool open, bool gaps, int steps)
    {
        int valence = gaps ? 7 : 6;
        using HalfEdgeMesh original = CreateFan(open, valence);
        ulong[] selection = (gaps ? new[] { 2, 3, 5 } : Enumerable.Range(1, valence))
            .Select(index => FindEdge(original, 0, (ulong)index).Id)
            .ToArray();
        MeshEdge originalEdge = original.GetEdge(new HalfEdgeID(selection[0]));
        float firstUV = original.Triangulate(original.GetFace(originalEdge.First)).UVs[0].Y;
        float secondUV = original.Triangulate(original.GetFace(originalEdge.Second)).UVs[0].Y;
        AssertThat(firstUV != secondUV).IsTrue();
        Basis basis = Basis.FromScale(new Vector3(1.4f, 0.7f, 1.8f));
        AssertThat(original.FindBevelWidthLimit(selection, basis, out float limit)).IsNull();
        (ulong, VertexID, VertexID)[]? topology = null;
        foreach (float shape in new[] { 0f, 0.32f, 0.74f, 1f })
        {
            using HalfEdgeMesh mesh = original.Copy();
            using MeshRecording recording = mesh.BeginRecording();
            AssertThat(mesh.BevelEdges(selection, basis, new(steps, shape, limit * 0.35f)))
                .IsNull();
            AssertValidBevel(mesh);
            MeshEdge centerline = mesh.GetEdge(originalEdge.First);
            AssertThat(
                    mesh.Triangulate(mesh.GetFace(centerline.First))
                        .UVs.All(uv => Mathf.IsEqualApprox(uv.Y, firstUV))
                )
                .IsTrue();
            AssertThat(
                    mesh.Triangulate(mesh.GetFace(centerline.Second))
                        .UVs.All(uv => Mathf.IsEqualApprox(uv.Y, secondUV))
                )
                .IsTrue();
            var signature = EdgeSignature(mesh);
            topology ??= signature;
            AssertThat(signature.SequenceEqual(topology)).IsTrue();
            if (open)
            {
                AssertThat(mesh.GetVertexPosition(new VertexID(0))).IsEqual(Vector3.Zero);
                int boundarySpokes = 0;
                foreach (HalfEdgeID spoke in mesh.HalfEdges(new VertexID(0)))
                {
                    MeshEdge edge = mesh.GetEdge(spoke);
                    if (!mesh.GetFace(edge.First).IsValid || !mesh.GetFace(edge.Second).IsValid)
                    {
                        boundarySpokes++;
                    }
                }
                AssertThat(boundarySpokes).IsEqual(2);
            }
        }
    }

    [TestCase]
    public void ConnectedEdgesShareASingleMiterAtEveryStep()
    {
        using HalfEdgeMesh original = CreateBox();
        MeshEdge first = FindEdge(original, 0, 1);
        MeshEdge second = FindEdge(original, 0, 4);
        ulong[] selection = [first.Id, second.Id];
        Vector3 origin = original.GetVertexPosition(new VertexID(0));
        byte[] before = original.Serialize();
        foreach (float shape in new[] { 0f, 0.5f, 1f })
        {
            using HalfEdgeMesh mesh = original.Copy();
            using MeshRecording recording = mesh.BeginRecording();
            AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(2, shape, 0.5f))).IsNull();
            AssertThat(mesh.FindTopologyError()).IsNull();
            AssertThat(mesh.VertexCount).IsEqual(20);
            AssertThat(mesh.FaceCount).IsEqual(14);
            AssertThat(mesh.Triangulate().TriangleFaceIds.Distinct().Count()).IsEqual(14);

            Vector3 top = origin + new Vector3(0.5f, 0f, 0.5f);
            Vector3 side = origin + Vector3.Up * 0.5f;
            VertexID topCorner = FindVertex(mesh, top);
            FindVertex(mesh, side);
            Vector3 expectedCrease = top.Lerp(side, 0.5f).Lerp(origin, shape);
            AssertThat(mesh.GetVertexPosition(new VertexID(0)).IsEqualApprox(expectedCrease))
                .IsTrue();
            if (shape == 1f)
            {
                VertexID inner = FindVertex(mesh, origin + new Vector3(0.25f, 0f, 0.25f));
                FindEdge(mesh, 0, inner.Value);
                FindEdge(mesh, inner.Value, topCorner.Value);
            }
            AssertThat(mesh.GetEdge(first.First).Id == first.Id).IsTrue();
            AssertThat(mesh.GetEdge(second.First).Id == second.Id).IsTrue();
            mesh.Revert(recording.Commit());
            AssertThat(mesh.Serialize().SequenceEqual(before)).IsTrue();
        }
    }

    [TestCase]
    public void ClosedEdgeLoopUsesTheTightestWidthBeforeTheInsetCollapses()
    {
        using HalfEdgeMesh mesh = CreateBox();
        ulong[] loop =
        [
            FindEdge(mesh, 0, 1).Id,
            FindEdge(mesh, 1, 5).Id,
            FindEdge(mesh, 5, 4).Id,
            FindEdge(mesh, 4, 0).Id,
        ];
        AssertThat(mesh.FindBevelWidthLimit(loop, Basis.Identity, out float limit)).IsNull();
        AssertThat(limit is > 0.99f and < 1f).IsTrue();
        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.BevelEdges(loop, Basis.Identity, new(3, 0.5f, limit))).IsNull();
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.VertexCount).IsEqual(32);
        AssertThat(mesh.FaceCount).IsEqual(30);
        AssertThat(mesh.Triangulate().TriangleFaceIds.Distinct().Count()).IsEqual(30);
    }

    [TestCase]
    public void TheMiterFollowsTheBisectorOfAnAcuteCorner()
    {
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateCylinder(new(2f, 2f, 3));
        ulong[] selection = [FindEdge(mesh, 0, 2).Id, FindEdge(mesh, 0, 4).Id];
        Vector3 origin = mesh.GetVertexPosition(new VertexID(0));
        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(1, 1f, 0.25f))).IsNull();
        FindEdge(mesh, 0, FindVertex(mesh, origin + Vector3.Left * 0.5f).Value);
        AssertThat(mesh.FindTopologyError()).IsNull();
    }

    [TestCase]
    public void ASubdividedCreaseContinuesStraightThroughAValenceTwoVertex()
    {
        using HalfEdgeMesh mesh = new();
        VertexID left = mesh.AddVertex(Vector3.Left);
        VertexID middle = mesh.AddVertex(Vector3.Zero);
        VertexID right = mesh.AddVertex(Vector3.Right);
        VertexID upperRight = mesh.AddVertex(Vector3.Right + Vector3.Up);
        VertexID upperLeft = mesh.AddVertex(Vector3.Left + Vector3.Up);
        VertexID backRight = mesh.AddVertex(Vector3.Right + Vector3.Back);
        VertexID backLeft = mesh.AddVertex(Vector3.Left + Vector3.Back);
        AssertThat(mesh.AddFace([left, middle, right, upperRight, upperLeft]).IsValid).IsTrue();
        AssertThat(mesh.AddFace([right, middle, left, backLeft, backRight]).IsValid).IsTrue();
        ulong[] selection =
        [
            FindEdge(mesh, left.Value, middle.Value).Id,
            FindEdge(mesh, middle.Value, right.Value).Id,
        ];

        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(1, 1f, 0.25f))).IsNull();
        FindEdge(mesh, middle.Value, FindVertex(mesh, Vector3.Up * 0.25f).Value);
        FindEdge(mesh, middle.Value, FindVertex(mesh, Vector3.Back * 0.25f).Value);
        AssertThat(mesh.FindTopologyError()).IsNull();
        AssertThat(mesh.Triangulate().TriangleFaceIds.Distinct().Count()).IsEqual(6);
    }

    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void ConnectedEdgesBevelAConcaveCorner(int valence)
    {
        using HalfEdgeMesh mesh = new();
        Vector2[] outline = [new(0, 0), new(3, 0), new(3, 1), new(1, 1), new(1, 3), new(0, 3)];
        VertexID[] bottom = outline
            .Select(point => mesh.AddVertex(new Vector3(point.X, 0, point.Y)))
            .ToArray();
        VertexID[] top = outline
            .Select(point => mesh.AddVertex(new Vector3(point.X, 1, point.Y)))
            .ToArray();
        AssertThat(mesh.AddFace(bottom).IsValid).IsTrue();
        for (int index = 0; index < outline.Length; index++)
        {
            int next = (index + 1) % outline.Length;
            if (index == 2 && valence == 4)
            {
                AssertThat(mesh.AddFace([bottom[next], bottom[index], top[index]]).IsValid)
                    .IsTrue();
                AssertThat(mesh.AddFace([bottom[next], top[index], top[next]]).IsValid).IsTrue();
                continue;
            }
            AssertThat(mesh.AddFace([bottom[next], bottom[index], top[index], top[next]]).IsValid)
                .IsTrue();
        }
        Array.Reverse(top);
        AssertThat(mesh.AddFace(top).IsValid).IsTrue();

        ulong[] selection = valence switch
        {
            2 => [FindEdge(mesh, 2, 3).Id, FindEdge(mesh, 3, 4).Id],
            3 => [FindEdge(mesh, 2, 3).Id, FindEdge(mesh, 3, 4).Id, FindEdge(mesh, 3, 9).Id],
            _ => [FindEdge(mesh, 3, 4).Id, FindEdge(mesh, 3, 8).Id, FindEdge(mesh, 3, 9).Id],
        };
        AssertThat(mesh.FindBevelWidthLimit(selection, Basis.Identity, out float limit)).IsNull();
        foreach (float shape in valence > 2 ? new[] { 1f, 0.5f, 0f } : new[] { 1f })
        {
            using MeshRecording recording = mesh.BeginRecording();
            float width = MathF.Min(0.25f, limit * 0.75f);
            AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(2, shape, width))).IsNull();
            FindVertex(mesh, new Vector3(1f - width, 0, 1f - width));
            if (valence == 2)
            {
                FindEdge(
                    mesh,
                    3,
                    FindVertex(mesh, new Vector3(1f - width / 2f, 0, 1f - width / 2f)).Value
                );
                AssertThat(mesh.FaceCount).IsEqual(16);
            }
            AssertValidBevel(mesh);
        }
    }

    [TestCase]
    public void ALoopWithABranchAndADisjointEdgeCanBeBeveledTogether()
    {
        using HalfEdgeMesh mesh = CreateBox();
        (ulong A, ulong B)[] targets = [(0, 1), (1, 5), (5, 4), (4, 0), (0, 3), (2, 6)];
        ulong[] selection = targets.Select(edge => FindEdge(mesh, edge.A, edge.B).Id).ToArray();
        AssertThat(mesh.FindBevelWidthLimit(selection, Basis.Identity, out float limit)).IsNull();
        using MeshRecording recording = mesh.BeginRecording();
        AssertThat(mesh.BevelEdges(selection, Basis.Identity, new(3, 0.6f, limit * 0.5f))).IsNull();
        AssertValidBevel(mesh);
    }

    [TestCase]
    public void TwoJunctionsLeaveRoomForTheCenterlineOfAShortEdge()
    {
        using HalfEdgeMesh mesh = CreateBox();
        ulong[] selection = EdgeIds(mesh);
        Basis basis = Basis.FromScale(new Vector3(0.1f, 1f, 2f));
        AssertThat(mesh.FindBevelWidthLimit(selection, basis, out float limit)).IsNull();
        AssertThat(limit is > 0.099f and < 0.1f).IsTrue();
        foreach (float width in new[] { (float)BevelOptions.MinWidth, limit })
        {
            using MeshRecording recording = mesh.BeginRecording();
            AssertThat(mesh.BevelEdges(selection, basis, new(3, 0.67f, width))).IsNull();
            AssertValidBevel(mesh);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task WidthSliderSnapsWhileTypedWidthsKeepTheirPrecision()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        float? previousSnap = GlobalSettings.GridSnapSize;
        BevelSettings settings = new();
        tree.Root.AddChild(settings);
        try
        {
            GlobalSettings.GridSnapSize = 0.25f;
            settings.SetOptions(new(1, 0.5f, 0.1f), 1.93f);
            settings.SetStatus(editable: true, canApply: true, message: null);
            BevelOptions? preview = null;
            List<BevelOptions> edits = [];
            int applyRequests = 0;
            settings.PreviewChanged += options => preview = options;
            settings.OptionsEdited += edits.Add;
            settings.ApplyRequested += () => applyRequests++;
            HSlider slider = settings.GetNode<HSlider>("Width/Slider");
            LineEdit number = settings.GetNode<LineEdit>("Width/Value");

            slider.EmitSignal(Slider.SignalName.DragStarted);
            slider.Value = 0.62;
            AssertThat(preview?.Width == 0.5f).IsTrue();
            slider.Value = slider.MaxValue;
            AssertThat(preview?.Width == 1.75f).IsTrue();
            AssertThat(edits.Count).IsEqual(0);
            slider.EmitSignal(Slider.SignalName.DragEnded, true);
            AssertThat(edits.Count).IsEqual(1);
            AssertThat(edits[0].Width).IsEqual(1.75f);
            AssertThat(applyRequests).IsEqual(0);

            number.EmitSignal(LineEdit.SignalName.TextSubmitted, "1.92345");
            AssertThat(preview?.Width == 1.92345f).IsTrue();
            AssertThat(edits.Count).IsEqual(2);
            AssertThat(edits[1].Width).IsEqual(1.92345f);
            AssertThat(applyRequests).IsEqual(0);
            preview = null;
            GlobalSettings.GridSnapSize = 0.5f;
            AssertThat(number.Text).IsEqual("1.92345");
            AssertThat(preview is null).IsTrue();
            slider.Value = 0.77;
            AssertThat(preview?.Width == 1f).IsTrue();

            GlobalSettings.GridSnapSize = 2f;
            AssertThat(slider.Editable).IsFalse();
            AssertThat(number.Editable).IsTrue();
            number.EmitSignal(LineEdit.SignalName.TextSubmitted, "0.67123");
            AssertThat(preview?.Width == 0.67123f).IsTrue();

            GlobalSettings.GridSnapSize = null;
            AssertThat(slider.Editable).IsTrue();
            slider.Value = 0.783;
            AssertThat(preview?.Width == 0.783f).IsTrue();
            settings.GetNode<Button>("Apply").EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(applyRequests).IsEqual(1);
        }
        finally
        {
            settings.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    [RequireGodotRuntime]
    public async Task ApplyAndHistoryUseOneBevelAcrossMeshes(bool junctions)
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh first = CreateBox();
        using HalfEdgeMesh second = CreateBox();
        byte[] originalFirst = first.Serialize();
        byte[] originalSecond = second.Serialize();
        string savePath = Path.Combine(Path.GetTempPath(), $"bevel-{Guid.NewGuid():N}.treditor");
        float? previousSnap = GlobalSettings.GridSnapSize;
        try
        {
            GlobalSettings.GridSnapSize = 0.25f;
            Session session = app.CurrentSession;
            CommandStack commands = session.Commands;
            Guid firstId = app.CurrentDocument.AddMesh(
                first,
                new Transform3D(Basis.FromScale(Vector3.One * 10), Vector3.Zero)
            );
            Guid secondId = app.CurrentDocument.AddMesh(
                second,
                new Transform3D(Basis.FromScale(new Vector3(1, 5, 5)), Vector3.Up * 30)
            );
            var firstEdges = app.GetNode<MultiMeshInstance3D>($"%World/MeshEdges_{firstId:N}");
            var secondEdges = app.GetNode<MultiMeshInstance3D>($"%World/MeshEdges_{secondId:N}");
            AssertThat(firstEdges.Multimesh.InstanceCount).IsEqual(12);
            AssertThat(secondEdges.Multimesh.InstanceCount).IsEqual(12);
            ulong selected = FindEdge(first, 0, 1).Id;
            ulong neighbor = FindEdge(first, 0, 4).Id;
            ulong[] firstSelection = junctions ? EdgeIds(first) : [selected, neighbor];
            int firstFaceCount = junctions ? 294 : 18;
            app.SetSelectionMode(SelectionMode.Edge);
            commands.Execute(
                new SelectionChangedCommand(
                    session.Selection,
                    [new(firstId, [.. firstSelection]), new(secondId, [FindEdge(second, 0, 1).Id])]
                )
            );
            var selectedBeforeApply = session.Selection.Capture();
            MeshInstance3D rendered = app.GetNode<MeshInstance3D>($"%World/Mesh_{firstId:N}");
            Godot.Mesh? originalSurface = rendered.Mesh;
            var collision = (ConcavePolygonShape3D)
                app.GetNode<StaticBody3D>($"%World/Picking/Mesh_{firstId:N}")
                    .GetChild<CollisionShape3D>(0)
                    .Shape;
            Vector3[] originalCollision = collision.Data;
            SidePanelController sidePanel = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            using InputEventKey bevelKey = new() { PhysicalKeycode = Key.B, Pressed = true };
            app._Input(bevelKey);
            Control settings = sidePanel.CurrentToolSettings!;
            HSlider steps = settings.GetNode<HSlider>("Steps/Slider");
            HSlider widthSlider = settings.GetNode<HSlider>("Width/Slider");
            LineEdit width = settings.GetNode<LineEdit>("Width/Value");
            Button apply = settings.GetNode<Button>("Apply");
            AssertThat(rendered.Mesh != originalSurface).IsTrue();
            AssertThat(apply.Disabled).IsFalse();

            double mixedLimit = widthSlider.MaxValue;
            AssertThat(mixedLimit is > 9.99 and < 10).IsTrue();
            AssertThat(Mathf.Snapped(widthSlider.Value, widthSlider.Step)).IsEqual(5);
            AssertThat(width.Text).IsEqual("5");
            int beforeApply = commands.UndoCount;
            List<DocumentMeshChange> changes = [];
            app.CurrentDocument.MeshChanged += changes.Add;
            steps.EmitSignal(Slider.SignalName.DragStarted);
            steps.Value = 2;
            steps.Value = 3;
            AssertThat(commands.RetainedCount).IsEqual(beforeApply);
            steps.EmitSignal(Slider.SignalName.DragEnded, true);
            AssertThat(commands.UndoCount).IsEqual(beforeApply);
            AssertThat(commands.RetainedCount).IsEqual(beforeApply + 1);
            app._Input(bevelKey);
            using InputEventKey fillKey = new() { PhysicalKeycode = Key.F, Pressed = true };
            app._Input(fillKey);
            AssertThat(sidePanel.CurrentToolSettings == settings).IsTrue();
            AssertThat(commands.RetainedCount).IsEqual(beforeApply + 1);
            AssertThat(
                    app.GetNode<Label>(
                        "UI/MainArea/Viewport/Container/ToolFailureToast/Panel/Message"
                    ).Text
                )
                .IsEqual("Finish or cancel the current edit first.");
            steps.EmitSignal(Slider.SignalName.DragStarted);
            steps.Value = 2;
            steps.Value = 3;
            steps.EmitSignal(Slider.SignalName.DragEnded, false);
            AssertThat(commands.RetainedCount).IsEqual(beforeApply + 1);
            AssertThat(first.FaceCount).IsEqual(firstFaceCount);
            AssertThat(second.FaceCount).IsEqual(12);
            AssertThat(firstEdges.Multimesh.InstanceCount).IsEqual(EdgeIds(first).Length);
            AssertThat(secondEdges.Multimesh.InstanceCount).IsEqual(EdgeIds(second).Length);
            AssertThat(changes.Count).IsEqual(0);

            void PressKey(Key keycode)
            {
                using InputEventKey key = new() { Keycode = keycode, Pressed = true };
                app.GetViewport().PushInput(key);
            }

            width.GrabFocus();
            width.Text = "11";
            PressKey(Key.Enter);
            AssertThat(width.HasFocus()).IsTrue();
            AssertThat(apply.Disabled).IsTrue();
            AssertThat(settings.GetChildren().OfType<Label>().Last().Text)
                .Contains("Enter a width");
            AssertThat(commands.RetainedCount).IsEqual(beforeApply + 1);
            width.Text = "4.12345";
            PressKey(Key.Enter);
            AssertThat(width.HasFocus()).IsFalse();
            AssertThat(width.Text).IsEqual("4.12345");
            AssertThat(apply.Disabled).IsFalse();
            AssertThat(commands.RetainedCount).IsEqual(beforeApply + 2);
            AssertThat(sidePanel.CurrentToolSettings == settings).IsTrue();

            var firstPreview = EdgeSignature(first);
            var secondPreview = EdgeSignature(second);
            Vector3[] firstPreviewPositions = first.Triangulate().Vertices;
            Vector3[] secondPreviewPositions = second.Triangulate().Vertices;
            if (junctions)
            {
                PressKey(Key.Enter);
            }
            else
            {
                apply.EmitSignal(BaseButton.SignalName.Pressed);
            }
            AssertThat(commands.UndoCount).IsEqual(beforeApply + 1);
            AssertThat(commands.NextUndo is BevelEdgesCommand).IsTrue();
            AssertThat(sidePanel.CurrentToolSettings is null).IsTrue();
            AssertThat(selectedBeforeApply.Matches(session.Selection)).IsTrue();
            AssertThat(app.CurrentDocument.GetMesh(firstId) == first).IsTrue();
            AssertThat(app.CurrentDocument.GetMesh(secondId) == second).IsTrue();
            AssertThat(EdgeSignature(first).SequenceEqual(firstPreview)).IsTrue();
            AssertThat(EdgeSignature(second).SequenceEqual(secondPreview)).IsTrue();
            AssertThat(changes.Select(change => change.MeshId).SequenceEqual([firstId, secondId]))
                .IsTrue();
            Vector3[] appliedCollision = collision.Data;
            AssertThat(appliedCollision.SequenceEqual(originalCollision)).IsFalse();
            byte[] firstApplied = first.Serialize();
            byte[] secondApplied = second.Serialize();
            app.SaveDocument(savePath);
            byte[] saved = File.ReadAllBytes(savePath);

            changes.Clear();
            AssertThat(commands.Undo()).IsTrue();
            Control reopened = sidePanel.CurrentToolSettings!;
            AssertThat(reopened is BevelSettings).IsTrue();
            AssertThat(reopened.GetNode<LineEdit>("Width/Value").Text).IsEqual("4.12345");
            AssertThat(reopened.GetNode<HSlider>("Width/Slider").MaxValue == mixedLimit).IsTrue();
            AssertThat(EdgeSignature(first).SequenceEqual(firstPreview)).IsTrue();
            AssertThat(EdgeSignature(second).SequenceEqual(secondPreview)).IsTrue();
            AssertThat(first.Triangulate().Vertices.SequenceEqual(firstPreviewPositions)).IsTrue();
            AssertThat(second.Triangulate().Vertices.SequenceEqual(secondPreviewPositions))
                .IsTrue();
            AssertThat(collision.Data.SequenceEqual(appliedCollision)).IsTrue();
            AssertThat(changes.Count).IsEqual(0);
            app.SaveDocument(savePath);
            AssertThat(File.ReadAllBytes(savePath).SequenceEqual(saved)).IsTrue();
            FileMenuController menu = app.GetNode<FileMenuController>(
                "UI/TitleBarArea/MenuBar/File"
            );
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(2));
            menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(3));
            AssertThat(menu.GetNode<FileDialog>("SaveDocumentDialog").Visible).IsFalse();

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(reopened.GetNode<HSlider>("Steps/Slider").Value).IsEqual(3);
            AssertThat(reopened.GetNode<LineEdit>("Width/Value").Text).IsEqual("5");
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(reopened.GetNode<HSlider>("Steps/Slider").Value).IsEqual(1);
            EditMenuController editMenu = app.GetNode<EditMenuController>(
                "UI/TitleBarArea/MenuBar/Edit"
            );
            AssertThat(editMenu.GetItemText(0)).IsEqual("Undo Switch to Bevel");
            AssertThat(editMenu.GetItemText(1)).IsEqual("Redo Bevel Settings");
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidePanel.CurrentToolSettings is null).IsTrue();
            AssertThat(first.Serialize().SequenceEqual(originalFirst)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(originalSecond)).IsTrue();
            AssertThat(firstEdges.Multimesh.InstanceCount).IsEqual(12);
            AssertThat(secondEdges.Multimesh.InstanceCount).IsEqual(12);
            AssertThat(commands.Redo()).IsTrue();
            reopened = sidePanel.CurrentToolSettings!;
            AssertThat(reopened.GetNode<HSlider>("Steps/Slider").Value).IsEqual(1);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(reopened.GetNode<HSlider>("Steps/Slider").Value).IsEqual(3);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(reopened.GetNode<LineEdit>("Width/Value").Text).IsEqual("4.12345");
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(sidePanel.CurrentToolSettings is null).IsTrue();
            AssertThat(first.Serialize().SequenceEqual(firstApplied)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(secondApplied)).IsTrue();

            AssertThat(commands.Undo()).IsTrue();
            sidePanel.CurrentToolSettings!.GetNode<LineEdit>("Width/Value").GrabFocus();
            PressKey(Key.Escape);
            AssertThat(sidePanel.CurrentToolSettings is null).IsTrue();
            AssertThat(first.Serialize().SequenceEqual(originalFirst)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(originalSecond)).IsTrue();
            AssertThat(collision.Data.SequenceEqual(originalCollision)).IsTrue();
            AssertThat(commands.NextUndo is ChangeToolCommand).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidePanel.CurrentToolSettings is BevelSettings).IsTrue();
            AssertThat(EdgeSignature(first).SequenceEqual(firstPreview)).IsTrue();

            sidePanel
                .CurrentToolSettings!.GetNode<Button>("Apply")
                .EmitSignal(Button.SignalName.Pressed);
            app.SetSelectionMode(SelectionMode.Face);
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(commands.RedoCount).IsEqual(2);
            AssertThat(editMenu.GetItemText(1)).IsEqual("Redo Bevel Settings");
            sidePanel.CurrentToolSettings!.GetNode<HSlider>("Shape/Slider").Value = 0.9;
            AssertThat(commands.RedoCount).IsEqual(0);
            AssertThat(commands.CanRedo).IsFalse();
            AssertThat(commands.Redo()).IsFalse();
            AssertThat(editMenu.IsItemDisabled(1)).IsTrue();
            AssertThat(sidePanel.CurrentToolSettings is BevelSettings).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.GridSnapSize = previousSnap;
            File.Delete(savePath);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task SharedHistoryLimitRetainsAReplayableTailAcrossBevelVisits()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = CreateBox();
        byte[] original = mesh.Serialize();
        try
        {
            Session session = app.CurrentSession;
            CommandStack commands = session.Commands;
            Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
            app.SetSelectionMode(SelectionMode.Edge);
            commands.Execute(
                new SelectionChangedCommand(
                    session.Selection,
                    [new(meshId, [FindEdge(mesh, 0, 1).Id])]
                )
            );
            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            EditMenuController editMenu = app.GetNode<EditMenuController>(
                "UI/TitleBarArea/MenuBar/Edit"
            );
            int secondSteps = CommandStack.HistoryLimit / 2;
            int firstSteps = secondSteps + 5;
            int retainedFirstSteps = CommandStack.HistoryLimit - secondSteps - 3;

            void EditShape(float start, int count)
            {
                HSlider shape = sidebar.CurrentToolSettings!.GetNode<HSlider>("Shape/Slider");
                for (int index = 1; index <= count; index++)
                {
                    shape.Value = start + index * 0.001;
                    AssertThat(commands.RetainedCount <= CommandStack.HistoryLimit).IsTrue();
                }
            }

            float ReadShape() =>
                (float)sidebar.CurrentToolSettings!.GetNode<HSlider>("Shape/Slider").Value;

            SelectTool<BevelTool>(sidebar);
            EditShape(0, firstSteps);
            SelectTool<TransformTool>(sidebar);
            SelectTool<BevelTool>(sidebar);
            EditShape(0.2f, secondSteps);
            sidebar
                .CurrentToolSettings!.GetNode<Button>("Apply")
                .EmitSignal(Button.SignalName.Pressed);
            byte[] applied = mesh.Serialize();
            AssertThat(commands.RetainedCount).IsEqual(CommandStack.HistoryLimit);

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(Mathf.IsEqualApprox(ReadShape(), 0.2f + secondSteps * 0.001f)).IsTrue();
            for (int index = 0; index < secondSteps; index++)
            {
                AssertThat(commands.Undo()).IsTrue();
            }
            AssertThat(ReadShape()).IsEqual(0.5f);
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(Mathf.IsEqualApprox(ReadShape(), firstSteps * 0.001f)).IsTrue();
            for (int index = 0; index < retainedFirstSteps; index++)
            {
                AssertThat(commands.Undo()).IsTrue();
            }
            AssertThat(Mathf.IsEqualApprox(ReadShape(), (firstSteps - retainedFirstSteps) * 0.001f))
                .IsTrue();
            AssertThat(commands.CanUndo).IsFalse();
            AssertThat(commands.Undo()).IsFalse();
            AssertThat(commands.RetainedCount).IsEqual(CommandStack.HistoryLimit);
            AssertThat(editMenu.GetItemText(1)).IsEqual("Redo Bevel Settings");

            for (int index = 0; index < retainedFirstSteps; index++)
            {
                AssertThat(commands.Redo()).IsTrue();
            }
            AssertThat(Mathf.IsEqualApprox(ReadShape(), firstSteps * 0.001f)).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(ReadShape()).IsEqual(0.5f);
            for (int index = 0; index < secondSteps; index++)
            {
                AssertThat(commands.Redo()).IsTrue();
            }
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(commands.CanRedo).IsFalse();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(applied)).IsTrue();
            AssertThat(commands.RetainedCount).IsEqual(CommandStack.HistoryLimit);

            AssertThat(commands.Undo()).IsTrue();
            EditShape(0.4f, CommandStack.HistoryLimit + 1);
            AssertThat(commands.UndoCount).IsEqual(0);
            float latestShape = ReadShape();
            sidebar
                .CurrentToolSettings!.GetNode<Button>("Apply")
                .EmitSignal(Button.SignalName.Pressed);
            byte[] latestApplied = mesh.Serialize();
            AssertThat(commands.RetainedCount).IsEqual(CommandStack.HistoryLimit);
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(ReadShape()).IsEqual(latestShape);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(latestApplied)).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task FailureOnLaterMeshRollsBackEveryPreviewTarget()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh first = CreateBox();
        using HalfEdgeMesh second = CreateBox();
        byte[] originalFirst = first.Serialize();
        byte[] originalSecond = second.Serialize();
        float? previousSnap = GlobalSettings.GridSnapSize;
        try
        {
            GlobalSettings.GridSnapSize = null;
            Document document = app.CurrentDocument;
            CommandStack commands = app.CurrentSession.Commands;
            Guid firstId = document.AddMesh(first, Transform3D.Identity);
            Guid secondId = document.AddMesh(
                second,
                new Transform3D(Basis.Identity, Vector3.Up * 3)
            );
            app.SetSelectionMode(SelectionMode.Edge);
            commands.Execute(
                new SelectionChangedCommand(
                    app.CurrentSession.Selection,
                    [
                        new(firstId, [FindEdge(first, 0, 1).Id]),
                        new(secondId, [FindEdge(second, 0, 1).Id, FindEdge(second, 4, 5).Id]),
                    ]
                )
            );
            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            SelectTool<BevelTool>(sidebar);

            Control settings = sidebar.CurrentToolSettings!;
            HSlider width = settings.GetNode<HSlider>("Width/Slider");
            Button apply = settings.GetNode<Button>("Apply");
            Label status = settings.GetChildren().OfType<Label>().Last();
            MeshInstance3D rendered = app.GetNode<MeshInstance3D>($"%World/Mesh_{firstId:N}");
            int historyCount = commands.UndoCount;
            List<DocumentMeshChange> changes = [];
            document.MeshChanged += changes.Add;

            // Allow a width that fits the first mesh but overlaps two cuts on the second.
            width.MaxValue = 1.5;
            width.Value = 1.25;
            AssertThat(status.Text).Contains("Reduce Width");
            AssertThat(first.Serialize().SequenceEqual(originalFirst)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(originalSecond)).IsTrue();
            Godot.Mesh? baseSurface = rendered.Mesh;
            width.Value = 1.3;
            AssertThat(rendered.Mesh == baseSurface).IsTrue();
            AssertThat(apply.Disabled).IsTrue();

            width.Value = 0.25;
            Godot.Mesh? previewSurface = rendered.Mesh;
            AssertThat(previewSurface != baseSurface).IsTrue();
            AssertThat(apply.Disabled).IsFalse();
            var firstEdges = EdgeSignature(first);
            var secondEdges = EdgeSignature(second);
            width.Value = 1.25;
            AssertThat(apply.Disabled).IsTrue();
            apply.EmitSignal(BaseButton.SignalName.Pressed);
            AssertThat(rendered.Mesh != previewSurface).IsTrue();
            AssertThat(first.Serialize().SequenceEqual(originalFirst)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(originalSecond)).IsTrue();
            AssertThat(commands.UndoCount).IsEqual(historyCount);
            AssertThat(changes.Count).IsEqual(0);

            width.Value = 0.25;
            AssertThat(EdgeSignature(first).SequenceEqual(firstEdges)).IsTrue();
            AssertThat(EdgeSignature(second).SequenceEqual(secondEdges)).IsTrue();

            app.NewDocument();
            AssertThat(first.Serialize().SequenceEqual(originalFirst)).IsTrue();
            AssertThat(second.Serialize().SequenceEqual(originalSecond)).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GlobalSettings.GridSnapSize = previousSnap;
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task BevelLocksSelectionAndRestoresTheVisitThroughToolHistory()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        App app = GD.Load<PackedScene>("res://scenes/Root.tscn").Instantiate<App>();
        tree.Root.AddChild(app);
        using HalfEdgeMesh mesh = CreateBox();
        byte[] original = mesh.Serialize();
        try
        {
            Session session = app.CurrentSession;
            CommandStack commands = session.Commands;
            AssertThat(commands.CanUndo).IsFalse();

            Node selectionControls = app.GetNode(
                "UI/MainArea/TopSettingsBar/MarginContainer/HBoxContainer"
            );
            selectionControls.GetNode<Button>("Edge").EmitSignal(BaseButton.SignalName.Pressed);
            Guid meshId = app.CurrentDocument.AddMesh(mesh, Transform3D.Identity);
            MeshSelectionGroup selected = new(meshId, [FindEdge(mesh, 0, 1).Id]);
            commands.Execute(new SelectionChangedCommand(session.Selection, [selected]));

            SidePanelController sidebar = app.GetNode<SidePanelController>(
                "UI/MainArea/Viewport/SidePanel"
            );
            EditMenuController editMenu = app.GetNode<EditMenuController>(
                "UI/TitleBarArea/MenuBar/Edit"
            );
            int selectionHistoryCount = commands.UndoCount;
            SelectTool<BevelTool>(sidebar);
            AssertThat(commands.UndoCount).IsEqual(selectionHistoryCount + 1);
            AssertThat(sidebar.CurrentToolSettings is BevelSettings).IsTrue();
            AssertThat(editMenu.GetItemText(0)).IsEqual("Undo Switch to Bevel");

            Control? settings = sidebar.CurrentToolSettings;
            SelectTool<BevelTool>(sidebar);
            AssertThat(commands.UndoCount).IsEqual(selectionHistoryCount + 1);
            AssertThat(sidebar.CurrentToolSettings == settings).IsTrue();

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(editMenu.GetItemText(1)).IsEqual("Redo Switch to Bevel");
            SelectTool<TransformTool>(sidebar);
            AssertThat(commands.UndoCount).IsEqual(selectionHistoryCount);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is BevelSettings).IsTrue();

            Button face = selectionControls.GetNode<Button>("Face");
            AssertThat(face.Disabled).IsTrue();
            face.EmitSignal(BaseButton.SignalName.Pressed);
            app.SetSelectionMode(SelectionMode.Face);
            AssertThat(session.Selection.MeshSelections.Single()).IsEqual(selected);
            AssertThat(commands.UndoCount).IsEqual(selectionHistoryCount + 1);

            MeshInstance3D rendered = app.GetNode<MeshInstance3D>($"%World/Mesh_{meshId:N}");
            Godot.Mesh? beforeEdit = rendered.Mesh;
            HSlider steps = sidebar.CurrentToolSettings!.GetNode<HSlider>("Steps/Slider");
            AssertThat(steps.Editable).IsTrue();
            steps.Value = 2;
            steps.EmitSignal(Slider.SignalName.DragEnded, true);
            AssertThat(rendered.Mesh != beforeEdit).IsTrue();
            using InputEventKey escape = new() { Keycode = Key.Escape, Pressed = true };
            app._Input(escape);
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(face.Disabled).IsFalse();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();

            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings!.GetNode<HSlider>("Steps/Slider").Value)
                .IsEqual(2);
            AssertThat(session.Selection.MeshSelections.Single()).IsEqual(selected);
            AssertThat(commands.Redo()).IsTrue();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();
            AssertThat(commands.Undo()).IsTrue();
            AssertThat(sidebar.CurrentToolSettings is BevelSettings).IsTrue();
            app.NewDocument();
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(app.CurrentSession.Commands.CanUndo).IsFalse();
            AssertThat(mesh.Serialize().SequenceEqual(original)).IsTrue();

            SelectTool<FlipNormalsTool>(sidebar);
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
            AssertThat(app.CurrentSession.Commands.UndoCount).IsEqual(0);

            bool rejected = false;
            try
            {
                commands.Redo();
            }
            catch (ObjectDisposedException)
            {
                rejected = true;
            }
            AssertThat(rejected).IsTrue();
            AssertThat(app.CurrentSelectionMode).IsEqual(SelectionMode.Object);
            AssertThat(sidebar.CurrentToolSettings is null).IsTrue();
        }
        finally
        {
            app.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void SelectTool<TTool>(SidePanelController sidebar)
        where TTool : EditorTool =>
        sidebar
            .GetNode("MarginContainer/MainArea/ToolListScroll/ToolList/ToolButtons")
            .GetNode<Button>($"{typeof(TTool).Name}/Actions/Run")
            .EmitSignal(BaseButton.SignalName.Pressed);

    private static HalfEdgeMesh CreateBox() => PrimitiveMeshFactory.CreateBox(new(Vector3.One * 2));

    private static HalfEdgeMesh CreateFan(bool open, int valence)
    {
        HalfEdgeMesh mesh = new();
        VertexID center = mesh.AddVertex(Vector3.Zero);
        VertexID[] ring = Enumerable
            .Range(0, valence)
            .Select(index =>
            {
                float angle = index * Mathf.Tau / valence + 0.043f * index % 0.072f;
                float radius = 2f + 0.13f * index;
                return mesh.AddVertex(
                    new Vector3(
                        radius * Mathf.Cos(angle),
                        0.9f + index * 0.04f,
                        radius * Mathf.Sin(angle)
                    )
                );
            })
            .ToArray();
        for (int index = 0; index < (open ? ring.Length - 1 : ring.Length); index++)
        {
            AssertThat(
                    mesh.AddFace(
                        [center, ring[index], ring[(index + 1) % ring.Length]],
                        [new(0, index), new(1, index), new(2, index)]
                    ).IsValid
                )
                .IsTrue();
        }
        return mesh;
    }

    private static ulong[] EdgeIds(HalfEdgeMesh mesh) =>
        EdgeSignature(mesh).Select(edge => edge.Item1).ToArray();

    private static (ulong, VertexID, VertexID)[] EdgeSignature(HalfEdgeMesh mesh)
    {
        List<(ulong, VertexID, VertexID)> result = [];
        foreach (MeshEdge edge in mesh.Edges())
        {
            var (first, second) = mesh.GetVertices(edge);
            result.Add((edge.Id, first, second));
        }
        return [.. result];
    }

    private static HashSet<FaceID> Faces(HalfEdgeMesh mesh)
    {
        HashSet<FaceID> result = [];
        foreach (MeshEdge edge in mesh.Edges())
        {
            FaceID first = mesh.GetFace(edge.First);
            FaceID second = mesh.GetFace(edge.Second);
            if (first.IsValid)
            {
                result.Add(first);
            }
            if (second.IsValid)
            {
                result.Add(second);
            }
        }
        return result;
    }

    private static Vector3[] FacePositions(HalfEdgeMesh mesh, FaceID face)
    {
        List<Vector3> result = [];
        foreach (HalfEdgeID edge in mesh.HalfEdges(face))
        {
            result.Add(mesh.GetVertexPosition(mesh.GetOrigin(edge)));
        }
        return [.. result];
    }

    private static void AssertValidBevel(HalfEdgeMesh mesh)
    {
        AssertThat(mesh.FindTopologyError()).IsNull();
        HashSet<(VertexID, VertexID)> unique = [];
        foreach (var (_, a, b) in EdgeSignature(mesh))
        {
            AssertThat(unique.Add(a.CompareTo(b) < 0 ? (a, b) : (b, a))).IsTrue();
        }
        TriangulatedMesh triangulated = mesh.Triangulate();
        AssertThat(triangulated.TriangleFaceIds.Distinct().Count()).IsEqual(mesh.FaceCount);
        for (int index = 0; index < triangulated.Indices.Length; index += 3)
        {
            Vector3 a = triangulated.Vertices[triangulated.Indices[index]];
            Vector3 b = triangulated.Vertices[triangulated.Indices[index + 1]];
            Vector3 c = triangulated.Vertices[triangulated.Indices[index + 2]];
            AssertThat((b - a).Cross(c - a).LengthSquared() > 0f).IsTrue();
        }
    }

    private static VertexID FindVertex(HalfEdgeMesh mesh, Vector3 position)
    {
        return Enumerable
            .Range(0, mesh.VertexCount)
            .Select(mesh.GetVertexAt)
            .Single(vertex => mesh.GetVertexPosition(vertex).IsEqualApprox(position));
    }

    private static MeshEdge FindEdge(HalfEdgeMesh mesh, ulong first, ulong second)
    {
        foreach (MeshEdge edge in mesh.Edges())
        {
            (VertexID a, VertexID b) = mesh.GetVertices(edge);
            if ((a.Value == first && b.Value == second) || (a.Value == second && b.Value == first))
            {
                return edge;
            }
        }
        throw new InvalidOperationException("The box edge was not found.");
    }
}
