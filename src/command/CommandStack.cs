using System;
using System.Collections.Generic;

// Executes commands and keeps their undo and redo history.
public sealed class CommandStack
{
    private readonly Stack<Command> _undoStack = new();
    private readonly Stack<Command> _redoStack = new();

    internal CommandStack() { }

    internal ToolController? Tools { private get; set; }

    // Raised whenever the undo or redo history changes.
    public event Action? Changed;

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public int UndoCount => _undoStack.Count;

    public int RedoCount => _redoStack.Count;

    public Command? NextUndo => _undoStack.TryPeek(out Command? command) ? command : null;

    public Command? NextRedo => _redoStack.TryPeek(out Command? command) ? command : null;

    public void Execute(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);

        Tools?.PrepareCommand(command, recordPreviewExit: true);
        command.Execute();
        _undoStack.Push(command);
        _redoStack.Clear();
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (Tools?.TryUndoPreview() == true)
        {
            return true;
        }

        if (!CanUndo)
        {
            return false;
        }

        Command command = _undoStack.Peek();
        Tools?.PrepareCommand(command, recordPreviewExit: false);
        command.Undo();
        _undoStack.Pop();
        _redoStack.Push(command);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (Tools?.TryRedoPreview() == true)
        {
            return true;
        }

        if (!CanRedo)
        {
            return false;
        }

        Command command = _redoStack.Peek();
        Tools?.PrepareCommand(command, recordPreviewExit: false);
        command.Execute();
        _redoStack.Pop();
        _undoStack.Push(command);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        Changed?.Invoke();
    }
}
