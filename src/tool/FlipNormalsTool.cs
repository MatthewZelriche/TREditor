using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class FlipNormalsTool(Session session, PickingService picking) : ToolBase
{
    private readonly ObjectTransformBehavior _objectSelection = new(
        session.Document, session.Commands, session.Selection, picking, null
    );
    private Button? _applyButton;

    public override string Name => "Flip Normals";
    public override SelectionMode SupportedModes => SelectionMode.Object;

    public override Control CreateSettingsPanel()
    {
        _applyButton = new Button { Text = Name };
        _applyButton.Pressed += Apply;
        return _applyButton;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        ((Button)settingsPanel).Pressed -= Apply;
        _applyButton = null;
    }

    protected override void OnActivate()
    {
        session.Selection.Changed += RefreshAvailability;
        session.Document.MeshChanged += OnMeshChanged;
        RefreshAvailability();
    }

    protected override void OnDeactivate()
    {
        session.Selection.Changed -= RefreshAvailability;
        session.Document.MeshChanged -= OnMeshChanged;
    }

    protected override void OnViewportInputReceived(ViewportInputEvent input) =>
        _objectSelection.HandleSelectionInput(input);

    private void OnMeshChanged(DocumentMeshChange _) => RefreshAvailability();

    private void RefreshAvailability()
    {
        if (_applyButton is not null)
        {
            _applyButton.Disabled = !GetFlippableMeshes().Any();
        }
    }

    private void Apply()
    {
        Guid[] meshIds = GetFlippableMeshes().ToArray();
        if (meshIds.Length > 0)
        {
            session.Commands.Execute(new FlipNormalsCommand(session.Document, meshIds));
        }
    }

    private IEnumerable<Guid> GetFlippableMeshes()
    {
        if (session.Selection.Mode != SelectionMode.Object)
        {
            yield break;
        }

        foreach (MeshSelectionGroup group in session.Selection.MeshSelections)
        {
            if (session.Document.FindMesh(group.MeshId) is { FaceCount: > 0 })
            {
                yield return group.MeshId;
            }
        }
    }
}
