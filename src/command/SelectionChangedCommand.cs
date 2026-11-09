using System.Collections.Generic;
using System.Diagnostics;

internal sealed class SelectionChangedCommand : Command
{
    private readonly SelectionState _selection;
    private readonly SelectionState.Snapshot _after;
    private SelectionState.Snapshot? _before;

    public override string Name => "Change Selection";

    public SelectionChangedCommand(SelectionState selection, SelectionMode mode)
    {
        _selection = selection;
        _after = SelectionState.Snapshot.Empty(mode);
    }

    public SelectionChangedCommand(
        SelectionState selection,
        SelectionMode mode,
        IEnumerable<MeshSelectionGroup> meshSelections
    )
    {
        _selection = selection;
        _after = new SelectionState.Snapshot(mode, meshSelections);
    }

    public override void Execute()
    {
        _before ??= _selection.Capture();
        _selection.Apply(_after);
    }

    public override void Undo()
    {
        Debug.Assert(_before is not null);
        _selection.Apply(_before);
    }
}
