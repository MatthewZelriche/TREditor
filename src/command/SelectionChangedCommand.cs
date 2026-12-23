using System;
using System.Collections.Generic;
using System.Diagnostics;

internal sealed class SelectionChangedCommand : Command
{
    private readonly SelectionState _selection;
    private readonly SelectionState.Snapshot _after;
    private readonly (ToolController Controller, Type Before, Type After)? _toolChange;
    private SelectionState.Snapshot? _before;

    public override string Name => "Change Selection";

    public SelectionChangedCommand(
        SelectionState selection,
        IEnumerable<MeshSelectionGroup> meshSelections
    )
    {
        _selection = selection;
        _after = new SelectionState.Snapshot(selection.Mode, meshSelections);
    }

    public SelectionChangedCommand(
        ToolController tools,
        SelectionMode mode,
        Type beforeToolType,
        Type afterToolType
    )
    {
        _selection = tools.Selection;
        _after = SelectionState.Snapshot.Empty(mode);
        _toolChange = (tools, beforeToolType, afterToolType);
    }

    public override void Execute()
    {
        _before ??= _selection.Capture();
        Apply(_after, _toolChange?.After);
    }

    public override void Undo()
    {
        Debug.Assert(_before is not null);
        Apply(_before, _toolChange?.Before);
    }

    private void Apply(SelectionState.Snapshot snapshot, Type? toolType)
    {
        if (_toolChange is { } toolChange)
        {
            Debug.Assert(toolType is not null);
            toolChange.Controller.SetActiveTool(toolType, snapshot);
        }
        else
        {
            Debug.Assert(snapshot.Mode == _selection.Mode);
            _selection.Apply(snapshot);
        }
    }
}
