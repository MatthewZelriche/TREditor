using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class ToolRegistryTest
{
    [TestCase]
    public void CreatesRegisteredToolsFromFactories()
    {
        ToolRegistry registry = CreateRegistry();

        AssertThat(registry.GetTool<ObjectTool>().GetType()).IsEqual(typeof(ObjectTool));
        AssertThat(registry.GetTool<AllModesTool>().GetType()).IsEqual(typeof(AllModesTool));
    }

    [TestCase]
    public void IgnoresUnregisteredClasses()
    {
        ToolRegistry registry = CreateRegistry();

        bool found = registry.TryGetTool(out UnregisteredTool? tool);

        AssertThat(found).IsFalse();
        AssertThat(tool).IsNull();
    }

    [TestCase]
    public void CreatesEachRegisteredToolOnce()
    {
        ToolRegistry registry = CreateRegistry();

        ObjectTool first = registry.GetTool<ObjectTool>();
        ObjectTool second = registry.GetTool<ObjectTool>();

        AssertThat(ReferenceEquals(first, second)).IsTrue();
    }

    [TestCase]
    public void ProvidesSupportedSelectionModes()
    {
        ToolRegistry registry = CreateRegistry();

        AssertThat(registry.GetTool<ObjectTool>().SupportedModes)
            .IsEqual(SelectionMode.Object);
        AssertThat(registry.GetTool<AllModesTool>().SupportedModes)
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

        EditorTool[] objectTools = registry.GetToolsForMode(SelectionMode.Object).ToArray();
        EditorTool[] vertexTools = registry.GetToolsForMode(SelectionMode.Vertex).ToArray();

        AssertThat(objectTools.Any(tool => tool is ObjectTool)).IsTrue();
        AssertThat(objectTools.Any(tool => tool is AllModesTool)).IsTrue();
        AssertThat(vertexTools.Any(tool => tool is ObjectTool)).IsFalse();
        AssertThat(vertexTools.Any(tool => tool is AllModesTool)).IsTrue();
    }

    private sealed class ObjectTool : ToolBase
    {
        public override string Name => "Object";
        public override SelectionMode SupportedModes => SelectionMode.Object;

        protected override void OnViewportInputReceived(ViewportInputEvent @event) { }
    }

    private sealed class AllModesTool : ToolBase
    {
        public override string Name => "All modes";
        public override SelectionMode SupportedModes => AllSelectionModes;

        protected override void OnViewportInputReceived(ViewportInputEvent @event) { }
    }

    private sealed class UnregisteredTool : ToolBase
    {
        public override string Name => "Unregistered";
        public override SelectionMode SupportedModes => SelectionMode.Object;

        protected override void OnViewportInputReceived(ViewportInputEvent @event) { }
    }

    private static ToolRegistry CreateRegistry()
    {
        ToolRegistry registry = new();
        registry.Register(() => new ObjectTool());
        registry.Register(() => new AllModesTool());
        return registry;
    }
}
