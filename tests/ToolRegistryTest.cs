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

        AssertThat(registry.GetTool("Move").GetType()).IsEqual(typeof(MoveTool));
        AssertThat(registry.GetTool("Extrude").GetType()).IsEqual(typeof(ExtrudeTool));
    }

    [TestCase]
    public void IgnoresClassesWithoutAttribute()
    {
        ToolRegistry registry = CreateRegistry();

        AssertThat(registry.Tools.ContainsKey("Unregistered")).IsFalse();
    }

    [TestCase]
    public void LooksUpRegisteredToolsWithoutThrowing()
    {
        ToolRegistry registry = CreateRegistry();

        bool found = registry.TryGetTool("Extrude", out ToolBase? tool);

        AssertThat(found).IsTrue();
        AssertThat(tool?.GetType()).IsEqual(typeof(ExtrudeTool));
    }

    [TrTool]
    private sealed class MoveTool : ToolBase
    {
        public override string Name => "Move";

        protected override void OnInputReceived(ViewportInputEvent @event) { }
    }

    [TrTool]
    private sealed class ExtrudeTool : ToolBase
    {
        public override string Name => "Extrude";

        protected override void OnInputReceived(ViewportInputEvent @event) { }
    }

    private sealed class UnregisteredTool : ToolBase
    {
        public override string Name => "Unregistered";

        protected override void OnInputReceived(ViewportInputEvent @event) { }
    }

    private static ToolRegistry CreateRegistry()
    {
        ToolRegistry registry = new();
        registry.RegisterFrom(typeof(ToolRegistryTest).Assembly);
        return registry;
    }
}
