using System;
using System.Collections.Generic;
using System.Diagnostics;

// Executes commands and keeps their undo and redo history.
public sealed class CommandStack
{
    internal const int HistoryLimit = 100;

    private readonly List<HistoryEntry> _undoStack = [];
    private readonly List<HistoryEntry> _redoStack = [];

    internal CommandStack() { }

    internal ToolController? Tools { private get; set; }

    // Raised whenever the undo or redo history changes.
    public event Action? Changed;

    public bool CanUndo => NextUndoName is not null;

    public bool CanRedo => NextRedoName is not null;

    public int UndoCount => _undoStack.Count;

    public int RedoCount => _redoStack.Count;

    public Command? NextUndo => UndoCount > 0 ? _undoStack[^1].Command : null;

    public Command? NextRedo => RedoCount > 0 ? _redoStack[^1].Command : null;

    internal string? NextUndoName => Tools?.NextPreviewUndoName ?? NextUndo?.Name;

    internal string? NextRedoName => Tools?.NextPreviewRedoName ?? NextRedo?.Name;

    internal int RetainedCount
    {
        get
        {
            HashSet<InteractivePreviewSession> visits = new(ReferenceEqualityComparer.Instance);
            AddVisit(Tools?.ActivePreviewSession);
            AddVisits(_undoStack);
            AddVisits(_redoStack);
            int count = UndoCount + RedoCount;
            foreach (InteractivePreviewSession visit in visits)
            {
                count += visit.HistoryCount;
            }
            return count;

            void AddVisits(List<HistoryEntry> entries)
            {
                foreach (HistoryEntry entry in entries)
                {
                    AddVisit(entry.Before);
                    AddVisit(entry.After);
                }
            }

            void AddVisit(InteractivePreviewSession? visit)
            {
                if (visit is not null)
                {
                    visits.Add(visit);
                }
            }
        }
    }

    public void Execute(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);

        Tools?.PrepareCommand(command, recordPreviewExit: true);
        InteractivePreviewSession? before = Tools?.ActivePreviewSession;
        command.Execute();
        _undoStack.Add(new HistoryEntry(command, before, Tools?.ActivePreviewSession));
        before?.DiscardRedo();
        OnHistoryAdded();
    }

    internal void OnHistoryAdded()
    {
        // Adding history replaces the redo branch. Undo and Redo only move existing entries.
        _redoStack.Clear();
        int excess = RetainedCount - HistoryLimit;
        for (int index = 0; index < excess; index++)
        {
            TrimOldestUndo();
        }
        Debug.Assert(RetainedCount <= HistoryLimit);
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (Tools?.TryUndoPreview() == true)
        {
            Changed?.Invoke();
            return true;
        }

        if (UndoCount == 0)
        {
            return false;
        }

        HistoryEntry entry = _undoStack[^1];
        Tools?.PrepareCommand(entry.Command, recordPreviewExit: false);
        entry.Command.Undo();
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(entry);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (Tools?.TryRedoPreview() == true)
        {
            Changed?.Invoke();
            return true;
        }

        if (RedoCount == 0)
        {
            return false;
        }

        HistoryEntry entry = _redoStack[^1];
        Tools?.PrepareCommand(entry.Command, recordPreviewExit: false);
        entry.Command.Redo();
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(entry);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        Tools?.ActivePreviewSession?.ClearHistory();
        _undoStack.Clear();
        _redoStack.Clear();
        Changed?.Invoke();
    }

    private void TrimOldestUndo()
    {
        // Local steps precede the command that leaves their visit. If the entry command
        // has already been trimmed, advance the visit's baseline before trimming its exit.
        if (UndoCount == 0)
        {
            bool trimmed = Tools!.ActivePreviewSession!.TrimOldestUndo();
            Debug.Assert(trimmed);
        }
        else if (_undoStack[0].Before?.TrimOldestUndo() != true)
        {
            _undoStack.RemoveAt(0);
        }
    }

    private readonly record struct HistoryEntry(
        Command Command,
        InteractivePreviewSession? Before,
        InteractivePreviewSession? After
    );
}
