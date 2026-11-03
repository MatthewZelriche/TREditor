using System.Collections.Generic;
using System.Diagnostics;

internal sealed class SelectionChangedCommand : Command
{
    private readonly SelectionState.Snapshot _after;
    private SelectionState.Snapshot? _before;

    public override string Name => "Change Selection";

    public SelectionChangedCommand(SelectionMode mode)
    {
        _after = SelectionState.Snapshot.Empty(mode);
    }

    public SelectionChangedCommand(
        SelectionMode mode,
        IEnumerable<MeshSelectionGroup> meshSelections
    )
    {
        _after = new SelectionState.Snapshot(mode, meshSelections);
    }

    public override void Execute(Session session)
    {
        _before ??= session.Selection.Capture();
        session.Selection.Apply(_after);
    }

    public override void Undo(Session session)
    {
        Debug.Assert(_before is not null);
        session.Selection.Apply(_before);
    }
}
