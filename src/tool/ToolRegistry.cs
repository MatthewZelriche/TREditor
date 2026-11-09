using System;
using System.Collections.Generic;

// Registers tool factories and creates one tool instance per registration.
public sealed class ToolRegistry
{
    private readonly Dictionary<Type, Registration> _registrations = [];

    public void Register<TTool>(Func<TTool> factory)
        where TTool : ToolBase
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (!_registrations.TryAdd(typeof(TTool), new Registration(() => factory())))
        {
            throw new InvalidOperationException(
                $"Tool type '{typeof(TTool).FullName}' is already registered."
            );
        }
    }

    public bool TryGetTool(Type toolType, out ToolBase? tool)
    {
        ArgumentNullException.ThrowIfNull(toolType);
        if (!_registrations.TryGetValue(toolType, out Registration? registration))
        {
            tool = null;
            return false;
        }

        tool = registration.GetTool(toolType);
        return true;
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
        if (!TryGetTool(toolType, out ToolBase? tool))
        {
            throw new KeyNotFoundException(
                $"Tool type '{toolType.FullName}' is not registered."
            );
        }

        return tool!;
    }

    public TTool GetTool<TTool>()
        where TTool : ToolBase
    {
        return (TTool)GetTool(typeof(TTool));
    }

    public IEnumerable<ToolBase> GetToolsForMode(SelectionMode selectionMode)
    {
        foreach ((Type toolType, Registration registration) in _registrations)
        {
            ToolBase tool = registration.GetTool(toolType);
            if ((tool.SupportedModes & selectionMode) == selectionMode)
            {
                yield return tool;
            }
        }
    }

    private sealed class Registration(Func<ToolBase> factory)
    {
        private ToolBase? _tool;

        public ToolBase GetTool(Type registeredType)
        {
            if (_tool is not null)
            {
                return _tool;
            }

            _tool = factory();
            if (_tool.GetType() != registeredType)
            {
                throw new InvalidOperationException(
                    $"Factory for '{registeredType.FullName}' created "
                        + $"'{_tool.GetType().FullName}'."
                );
            }
            if (string.IsNullOrWhiteSpace(_tool.Name))
            {
                throw new InvalidOperationException(
                    $"Tool type '{registeredType.FullName}' must provide a non-empty name."
                );
            }

            return _tool;
        }
    }
}
