using System;
using Godot;
using TREditor.Mesh;

internal sealed class MergeVerticesTool : ToolBase
{
    private readonly Session _session;
    private readonly EditorVisualService _visuals;
    private readonly VertexTransformBehavior _vertexSelection;
    private MergeVerticesSettings? _settings;
    private VertexMergePosition _position = VertexMergePosition.Last;

    public override string Name => "Merge Vertices";
    public override SelectionMode SupportedModes => SelectionMode.Vertex;

    public MergeVerticesTool(Session session, PickingService picking, EditorVisualService visuals)
    {
        _session = session;
        _visuals = visuals;
        _vertexSelection = new(session.Document, session.Commands, session.Selection, picking, visuals);
    }

    public override Control CreateSettingsPanel()
    {
        PackedScene scene = GD.Load<PackedScene>(
            "res://src/ui/tool_settings_panels/MergeVerticesSettings.tscn"
        );
        _settings = scene.Instantiate<MergeVerticesSettings>();
        return _settings;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        _settings!.PositionSelected -= OnPositionSelected;
        _settings.MergeRequested -= MergeSelected;
        _settings = null;
    }

    protected override void OnActivate()
    {
        _settings!.SelectPosition(_position);
        _settings.PositionSelected += OnPositionSelected;
        _settings.MergeRequested += MergeSelected;
        _session.Selection.Changed += RefreshSelection;
        _session.Document.MeshChanged += OnMeshChanged;
        RefreshSelection();
    }

    protected override void OnDeactivate()
    {
        _session.Selection.Changed -= RefreshSelection;
        _session.Document.MeshChanged -= OnMeshChanged;
        _vertexSelection.ClearHover();
        _visuals.ClearComponentHighlights();
    }

    protected override void OnCameraLookStarted() => _vertexSelection.ClearHover();

    protected override void OnViewportInputReceived(ViewportInputEvent input) =>
        _vertexSelection.HandleSelectionInput(input);

    internal override bool TryHandleAppKeyInput(InputEventKey key, Control? focus)
    {
        if (
            focus is not OptionButton
            && key is { Pressed: true, Echo: false }
            && (key.Keycode is Key.Enter or Key.KpEnter
                || key.PhysicalKeycode is Key.Enter or Key.KpEnter)
        )
        {
            MergeSelected();
            return true;
        }

        return false;
    }

    private void MergeSelected()
    {
        string? reason = ResolveSelection(out MeshSelectionGroup? group, out HalfEdgeMesh? mesh);
        if (reason is null)
        {
            var command = new MergeVerticesCommand(
                _session.Document, _session.Selection, mesh!, group!, _position
            );
            try
            {
                _session.Commands.Execute(command);
                return;
            }
            catch (ArgumentException exception)
            {
                reason = exception.Message;
            }
        }
        _settings!.ShowWarning(reason);
    }

    private void OnPositionSelected(VertexMergePosition position) => _position = position;

    private void OnMeshChanged(DocumentMeshChange _) => RefreshSelection();

    private void RefreshSelection()
    {
        if (_session.Selection.Mode != SelectionMode.Vertex)
        {
            return;
        }
        _vertexSelection.ClearHover();
        _vertexSelection.RefreshVisuals();
        _settings!.SetUnavailableReason(ResolveSelection(out _, out _));
    }

    private string? ResolveSelection(out MeshSelectionGroup? group, out HalfEdgeMesh? mesh)
    {
        group = null;
        mesh = null;
        SelectionState selection = _session.Selection;
        if (selection.Mode != SelectionMode.Vertex || selection.IsEmpty)
        {
            return "Select at least two vertices from one mesh.";
        }
        if (selection.MeshSelections.Length != 1)
        {
            return "Selected vertices must belong to one mesh.";
        }

        group = selection.MeshSelections[0];
        if (group.Count < 2)
        {
            return "Select at least one more vertex from the same mesh.";
        }
        mesh = _session.Document.FindMesh(group.MeshId);
        if (mesh is not null)
        {
            foreach (ulong id in group.ComponentIds)
            {
                if (!mesh.ContainsVertex(new VertexID(id)))
                {
                    return "The selected vertices are missing or stale and cannot be merged.";
                }
            }
            return null;
        }
        return "The selected vertices are missing or stale and cannot be merged.";
    }
}
