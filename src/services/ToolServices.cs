using System;
using Godot;

class ToolServices
{
    private readonly Func<Session> _getCurrentSession;

    public readonly PickingService pickingService;
    public readonly EditorVisualService editorVisualService;
    public CommandStack Commands => _getCurrentSession().Commands;
    public SelectionState Selection => _getCurrentSession().Selection;

    public ToolServices(
        Func<Session> getCurrentSession,
        PickingService pickingService,
        Node3D visualRoot
    )
    {
        ArgumentNullException.ThrowIfNull(getCurrentSession);
        ArgumentNullException.ThrowIfNull(pickingService);
        _getCurrentSession = getCurrentSession;
        this.pickingService = pickingService;
        editorVisualService = new EditorVisualService(visualRoot);
    }
}
