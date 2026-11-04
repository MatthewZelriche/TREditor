using System;
using Godot;

class ToolServices
{
    private readonly Func<Session> _getCurrentSession;

    public readonly PickingService pickingService = new();
    public readonly EditorVisualService editorVisualService;
    public CommandStack Commands => _getCurrentSession().Commands;
    public SelectionState Selection => _getCurrentSession().Selection;

    public ToolServices(Func<Session> getCurrentSession, Node3D visualRoot)
    {
        ArgumentNullException.ThrowIfNull(getCurrentSession);
        _getCurrentSession = getCurrentSession;
        editorVisualService = new EditorVisualService(visualRoot);
    }
}
