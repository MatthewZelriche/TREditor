using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

internal sealed class FillFaceTool(
    Session session, PickingService picking, EditorVisualService visuals
) : ToolBase
{
    private readonly EdgeTransformBehavior _edgeSelection = new(
        session.Document, session.Commands, session.Selection, picking, visuals
    );
    private BoundaryFillTarget[] _targets = [];
    private Button? _fillButton;

    public override string Name => "Fill Face";
    public override SelectionMode SupportedModes => SelectionMode.Edge;

    public override Control CreateSettingsPanel()
    {
        _fillButton = new Button
        {
            Text = Name,
            TooltipText = "Fill the boundary loops touched by the selected edges.",
        };
        _fillButton.Pressed += FillSelection;
        return _fillButton;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        ((Button)settingsPanel).Pressed -= FillSelection;
        _fillButton = null;
    }

    protected override void OnActivate()
    {
        session.Selection.Changed += OnSelectionChanged;
        session.Document.MeshChanged += OnMeshChanged;
        OnSelectionChanged();
    }

    protected override void OnDeactivate()
    {
        session.Selection.Changed -= OnSelectionChanged;
        session.Document.MeshChanged -= OnMeshChanged;
        _targets = [];
        _edgeSelection.ClearHover();
        visuals.ClearComponentHighlights();
    }

    protected override void OnCameraLookStarted() => _edgeSelection.ClearHover();

    protected override void OnViewportInputReceived(ViewportInputEvent input) =>
        _edgeSelection.HandleSelectionInput(input);

    private void OnSelectionChanged()
    {
        _edgeSelection.ClearHover();
        _edgeSelection.RefreshVisuals();
        RefreshTargets();
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        if (
            change.Kind != DocumentMeshChangeKind.Transform
            && _edgeSelection.IsSelected(change.MeshId)
        )
        {
            RefreshTargets();
        }
    }

    private void RefreshTargets()
    {
        List<BoundaryFillTarget> targets = [];
        foreach (MeshSelectionGroup group in session.Selection.MeshSelections)
        {
            if (session.Document.FindMesh(group.MeshId) is { } mesh)
            {
                List<BoundaryFill> fills = mesh.FindBoundaryFills(group.ComponentIds.AsSpan());
                if (fills.Count > 0)
                {
                    targets.Add(new BoundaryFillTarget(group.MeshId, fills));
                }
            }
        }
        _targets = [.. targets];
        _fillButton!.Disabled = _targets.Length == 0;
    }

    private void FillSelection()
    {
        if (_targets.Length > 0)
        {
            session.Commands.Execute(new FillFaceCommand(session.Document, _targets));
        }
    }
}
