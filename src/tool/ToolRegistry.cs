using System;
using System.Collections.Generic;

// Registers tool factories and creates one tool instance per registration.
public sealed class ToolRegistry
{
    private readonly Dictionary<Type, Registration> _registrations = [];

    public void Register<TTool>(Func<TTool> factory)
        where TTool : EditorTool
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (!_registrations.TryAdd(typeof(TTool), new Registration(() => factory())))
        {
            throw new InvalidOperationException(
                $"Tool type '{typeof(TTool).FullName}' is already registered."
            );
        }
    }

    public bool TryGetTool(Type toolType, out EditorTool? tool)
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
        where TTool : EditorTool
    {
        if (TryGetTool(typeof(TTool), out EditorTool? registeredTool))
        {
            tool = (TTool)registeredTool!;
            return true;
        }

        tool = null;
        return false;
    }

    public EditorTool GetTool(Type toolType)
    {
        ArgumentNullException.ThrowIfNull(toolType);
        if (!TryGetTool(toolType, out EditorTool? tool))
        {
            throw new KeyNotFoundException(
                $"Tool type '{toolType.FullName}' is not registered."
            );
        }

        return tool!;
    }

    public TTool GetTool<TTool>()
        where TTool : EditorTool
    {
        return (TTool)GetTool(typeof(TTool));
    }

    public IEnumerable<EditorTool> GetToolsForMode(SelectionMode selectionMode)
    {
        foreach ((Type toolType, Registration registration) in _registrations)
        {
            EditorTool tool = registration.GetTool(toolType);
            if (tool.Supports(selectionMode))
            {
                yield return tool;
            }
        }
    }

    private sealed class Registration(Func<EditorTool> factory)
    {
        private EditorTool? _tool;

        public EditorTool GetTool(Type registeredType)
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
