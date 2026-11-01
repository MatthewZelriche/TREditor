using System;

[Flags]
public enum SelectionMode
{
    Object = 1 << 0,
    Vertex = 1 << 1,
    Edge = 1 << 2,
    Face = 1 << 3,
}

// Holds transient selection state for an editing session.
public sealed class SelectionState
{
    public SelectionMode Mode { get; internal set; } = SelectionMode.Object;
}
