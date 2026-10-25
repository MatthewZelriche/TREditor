using System;
using System.Collections.Generic;
using System.Reflection;

// Discovers and registers ToolBase classes marked with TrToolAttribute.
public sealed class ToolRegistry
{
    private readonly Dictionary<string, ToolBase> _tools = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, ToolBase> Tools => _tools;

    public void RegisterFrom(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (Type type in assembly.GetTypes())
        {
            if (type.GetCustomAttribute<TrToolAttribute>() is null)
            {
                continue;
            }

            if (type.IsAbstract || !type.IsSubclassOf(typeof(ToolBase)))
            {
                throw new InvalidOperationException(
                    $"Tool type '{type.FullName}' must be a concrete {nameof(ToolBase)}."
                );
            }

            ToolBase tool = (ToolBase)Activator.CreateInstance(type, nonPublic: true)!;
            if (string.IsNullOrWhiteSpace(tool.Name))
            {
                throw new InvalidOperationException(
                    $"Tool type '{type.FullName}' must provide a non-empty name."
                );
            }

            if (!_tools.TryAdd(tool.Name, tool))
            {
                throw new InvalidOperationException(
                    $"A tool named '{tool.Name}' is already registered."
                );
            }
        }
    }

    public bool TryGetTool(string name, out ToolBase? tool)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _tools.TryGetValue(name, out tool);
    }

    public ToolBase GetTool(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _tools[name];
    }
}
