using System;
using System.Collections.Generic;

// Executes commands and keeps their undo and redo history.
public sealed class CommandStack
{
    private readonly Stack<Command> _undoStack = new();
    private readonly Stack<Command> _redoStack = new();
    private Document _document;

    public CommandStack(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
    }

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

        command.Execute(_document);
        _undoStack.Push(command);
        _redoStack.Clear();
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (!CanUndo)
        {
            return false;
        }

        Command command = _undoStack.Peek();
        command.Undo(_document);
        _undoStack.Pop();
        _redoStack.Push(command);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
        {
            return false;
        }

        Command command = _redoStack.Peek();
        command.Execute(_document);
        _redoStack.Pop();
        _undoStack.Push(command);
        Changed?.Invoke();
        return true;
    }

    public void SetDocument(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (ReferenceEquals(_document, document))
        {
            return;
        }

        Clear();
        _document = document;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        Changed?.Invoke();
    }
}
