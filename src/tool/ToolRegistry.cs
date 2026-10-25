using System;
using System.Collections.Generic;
using System.Reflection;

// Discovers and registers ToolBase classes marked with TrToolAttribute.
public sealed class ToolRegistry
{
    private readonly Dictionary<Type, ToolBase> _tools = [];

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

            if (!_tools.TryAdd(type, tool))
            {
                throw new InvalidOperationException(
                    $"Tool type '{type.FullName}' is already registered."
                );
            }
        }
    }

    public bool TryGetTool(Type toolType, out ToolBase? tool)
    {
        ArgumentNullException.ThrowIfNull(toolType);
        return _tools.TryGetValue(toolType, out tool);
    }

    public bool TryGetTool<TTool>(out TTool? tool)
        where TTool : ToolBase
    {
        if (TryGetTool(typeof(TTool), out ToolBase? registeredTool))
        {
            tool = (TTool)registeredTool!;
            return true;
        }

        tool = null;
        return false;
    }

    public ToolBase GetTool(Type toolType)
    {
        ArgumentNullException.ThrowIfNull(toolType);
        return _tools[toolType];
    }

    public TTool GetTool<TTool>()
        where TTool : ToolBase
    {
        return (TTool)GetTool(typeof(TTool));
    }

    public IEnumerable<ToolBase> GetToolsForMode(SelectionMode selectionMode)
    {
        foreach (ToolBase tool in _tools.Values)
        {
            if ((tool.SupportedModes & selectionMode) == selectionMode)
            {
                yield return tool;
            }
        }
    }
}
