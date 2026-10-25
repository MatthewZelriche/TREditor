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
    }

    [TrTool]
    private sealed class ExtrudeTool : ToolBase
    {
        public override string Name => "Extrude";
    }

    private sealed class UnregisteredTool : ToolBase
    {
        public override string Name => "Unregistered";
    }

    private static ToolRegistry CreateRegistry()
    {
        ToolRegistry registry = new();
        registry.RegisterFrom(typeof(ToolRegistryTest).Assembly);
        return registry;
    }
}
