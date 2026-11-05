using System;
using System.Threading.Tasks;
using Godot;
using GdUnit4;
using TREditor.Mesh;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class TransformToolTest
{
    [TestCase]
    [RequireGodotRuntime]
    public async Task ClickingMeshSelectsItsDocumentObject()
    {
        SceneTree tree = (SceneTree)Engine.GetMainLoop();
        Session session = new(new Document());
        using HalfEdgeMesh mesh = PrimitiveMeshFactory.CreateBox(
            new BoxDescription(Vector3.One)
        );
        Guid meshId = session.Document.AddMesh(mesh, Transform3D.Identity);
        Node3D visualRoot = new();
        tree.Root.AddChild(visualRoot);
        PickingService pickingService = new(visualRoot, session.Document);
        try
        {
            ToolServices services = new(() => session, pickingService, visualRoot);
            TestTransformTool tool = new();
            tool.SetServices(services);
            using InputEventMouseButton click = new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
            };
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);

            tool.ReceiveInput(
                new ViewportInputEvent(
                    new Ray(new Vector3(0f, 0f, 2f), Vector3.Forward),
                    click
                )
            );

            AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
            AssertThat(session.Selection.MeshSelections.Length).IsEqual(1);
            AssertThat(session.Selection.MeshSelections[0].MeshId).IsEqual(meshId);
            AssertThat(session.Commands.NextUndo?.Name).IsEqual("Change Selection");
        }
        finally
        {
            pickingService.Dispose();
            visualRoot.Free();
        }
    }

    private sealed class TestTransformTool : TransformTool
    {
        public void SetServices(ToolServices services)
        {
            _services = services;
        }

        public void ReceiveInput(ViewportInputEvent @event)
        {
            base.OnInputReceived(@event);
        }
    }
}
