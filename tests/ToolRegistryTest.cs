using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class ToolRegistryTest
{
    [TestCase]
    public void DiscoversAttributedTools()
    {
        ToolRegistry registry = CreateRegistry();

        AssertThat(registry.GetTool<PrimitiveTool>().GetType()).IsEqual(typeof(PrimitiveTool));
        AssertThat(registry.GetTool<TransformTool>().GetType()).IsEqual(typeof(TransformTool));
    }

    [TestCase]
    public void IgnoresClassesWithoutAttribute()
    {
        ToolRegistry registry = CreateRegistry();

        bool found = registry.TryGetTool(out UnregisteredTool? tool);

        AssertThat(found).IsFalse();
        AssertThat(tool).IsNull();
    }

    [TestCase]
    public void LooksUpRegisteredToolsWithoutThrowing()
    {
        ToolRegistry registry = CreateRegistry();

        bool found = registry.TryGetTool(out PrimitiveTool? tool);

        AssertThat(found).IsTrue();
        AssertThat(tool?.GetType()).IsEqual(typeof(PrimitiveTool));
    }

    [TestCase]
    public void ProvidesSupportedSelectionModes()
    {
        ToolRegistry registry = CreateRegistry();

        AssertThat(registry.GetTool<PrimitiveTool>().SupportedModes)
            .IsEqual(SelectionMode.Object);
        AssertThat(registry.GetTool<TransformTool>().SupportedModes)
            .IsEqual(
                SelectionMode.Object
                    | SelectionMode.Vertex
                    | SelectionMode.Edge
                    | SelectionMode.Face
            );
    }

    [TestCase]
    public void EnumeratesOnlyToolsSupportingTheSelectionMode()
    {
        ToolRegistry registry = CreateRegistry();

        ToolBase[] objectTools = registry.GetToolsForMode(SelectionMode.Object).ToArray();
        ToolBase[] vertexTools = registry.GetToolsForMode(SelectionMode.Vertex).ToArray();

        AssertThat(objectTools.Any(tool => tool is PrimitiveTool)).IsTrue();
        AssertThat(objectTools.Any(tool => tool is TransformTool)).IsTrue();
        AssertThat(vertexTools.Any(tool => tool is PrimitiveTool)).IsFalse();
        AssertThat(vertexTools.Any(tool => tool is TransformTool)).IsTrue();
    }

    private sealed class UnregisteredTool : ToolBase
    {
        public override string Name => "Unregistered";
        public override SelectionMode SupportedModes => SelectionMode.Object;

        protected override void OnInputReceived(ViewportInputEvent @event) { }
    }

    private static ToolRegistry CreateRegistry()
    {
        ToolRegistry registry = new();
        registry.RegisterFrom(typeof(ToolRegistryTest).Assembly);
        return registry;
    }
}
