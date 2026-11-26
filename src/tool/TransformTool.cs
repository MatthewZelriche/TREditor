using System;
using System.Collections.Generic;
using Godot;

class TransformTool : ToolBase
{
    private readonly Document _document;
    private readonly SelectionState _selection;
    private readonly EditorVisualService? _editorVisuals;
    private readonly Dictionary<SelectionMode, SelectionTransformBehavior> _behaviors;
    private SelectionTransformBehavior _activeBehavior;

    public override string Name => "Transform";
    public override SelectionMode SupportedModes => AllSelectionModes;
    public TransformMode Mode { get; private set; } = TransformMode.Translate;
    private TransformSpace CurrentSpace => _activeBehavior.SelectionMode == SelectionMode.Object
        ? TransformSpace.World
        : GlobalSettings.ComponentTransformSpace;

    public TransformTool(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService editorVisuals
    )
    {
        _document = document;
        _selection = selection;
        _editorVisuals = editorVisuals;
        _behaviors = CreateBehaviors(document, commands, selection, picking, editorVisuals);
        _activeBehavior = _behaviors[selection.Mode];
    }

    protected TransformTool(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking
    )
    {
        _document = document;
        _selection = selection;
        _editorVisuals = null;
        _behaviors = CreateBehaviors(document, commands, selection, picking, null);
        _activeBehavior = _behaviors[selection.Mode];
    }

    private static Dictionary<SelectionMode, SelectionTransformBehavior> CreateBehaviors(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
    {
        return new Dictionary<SelectionMode, SelectionTransformBehavior>
        {
            [SelectionMode.Object] = new ObjectTransformBehavior(
                document,
                commands,
                selection,
                picking,
                editorVisuals
            ),
            [SelectionMode.Vertex] = new VertexTransformBehavior(
                document,
                commands,
                selection,
                picking,
                editorVisuals
            ),
            [SelectionMode.Edge] = new EdgeTransformBehavior(
                document,
                commands,
                selection,
                picking,
                editorVisuals
            ),
            [SelectionMode.Face] = new FaceTransformBehavior(
                document,
                commands,
                selection,
                picking,
                editorVisuals
            ),
        };
    }

    protected override void OnActivate()
    {
        _activeBehavior = _behaviors[_selection.Mode];
        EnsureSupportedMode();
        _selection.Changed += OnSelectionChanged;
        _document.MeshChanged += OnMeshChanged;
        if (_editorVisuals is not null)
        {
            _editorVisuals.TransformGizmoBegin += OnTransformBegin;
            _editorVisuals.TransformGizmoChanged += OnTransformChanged;
            _editorVisuals.TransformGizmoEnd += OnTransformEnd;
            _editorVisuals.TransformGizmoCanceled += OnTransformCanceled;
            _editorVisuals.SetTransformGizmoMode(Mode);
        }
        RefreshVisuals();
    }

    protected override void OnDeactivate()
    {
        _selection.Changed -= OnSelectionChanged;
        _document.MeshChanged -= OnMeshChanged;
        if (_editorVisuals is not null)
        {
            _editorVisuals.TransformGizmoBegin -= OnTransformBegin;
            _editorVisuals.TransformGizmoChanged -= OnTransformChanged;
            _editorVisuals.TransformGizmoEnd -= OnTransformEnd;
            _editorVisuals.TransformGizmoCanceled -= OnTransformCanceled;
        }

        _activeBehavior.CancelTransform();
        _activeBehavior.ClearHover();
        _editorVisuals?.HideTransformGizmos();
        _editorVisuals?.ClearComponentHighlights();
    }

    protected override void OnInputReceived(ViewportInputEvent @event)
    {
        if (TrySetMode(@event.InputEvent))
        {
            @event.SourceViewport?.SetInputAsHandled();
            return;
        }

        if (
            _editorVisuals is not null
            && @event.SourceViewport is { } viewport
            && _editorVisuals.HandleTransformGizmoInput(viewport, @event.InputEvent)
        )
        {
            return;
        }

        if (@event.InputEvent is InputEventMouseMotion)
        {
            _activeBehavior.UpdateHover(@event.Ray, @event.ComponentPick);
            return;
        }

        if (
            @event.Ray is not { } ray
            || @event.InputEvent
                is not InputEventMouseButton
                {
                    ButtonIndex: MouseButton.Left,
                    Pressed: true,
                } button
        )
        {
            return;
        }

        _activeBehavior.HandleSelectionClick(
            ray,
            @event.ComponentPick,
            button.ShiftPressed
        );
    }

    private bool TrySetMode(InputEvent @event)
    {
        if (@event.IsActionPressed(AppActions.TransformRotate, exactMatch: true))
        {
            SetMode(TransformMode.Rotate);
            return true;
        }

        if (@event.IsActionPressed(AppActions.TransformTranslate, exactMatch: true))
        {
            SetMode(TransformMode.Translate);
            return true;
        }

        if (@event.IsActionPressed(AppActions.TransformScale, exactMatch: true))
        {
            SetMode(TransformMode.Scale);
            return true;
        }

        return false;
    }

    public void SetMode(TransformMode mode)
    {
        if (
            _activeBehavior.IsTransforming
            || Mode == mode
            || !_activeBehavior.Supports(mode)
        )
        {
            return;
        }

        Mode = mode;
        _editorVisuals?.SetTransformGizmoMode(mode);
    }

    private void OnSelectionChanged()
    {
        if (_activeBehavior.IsTransforming)
        {
            _activeBehavior.CancelTransform();
        }
        _activeBehavior.ClearHover();

        _activeBehavior = _behaviors[_selection.Mode];
        EnsureSupportedMode();
        RefreshVisuals();
    }

    private void EnsureSupportedMode()
    {
        if (_activeBehavior.Supports(Mode))
        {
            return;
        }

        Mode = TransformMode.Translate;
        _editorVisuals?.SetTransformGizmoMode(Mode);
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        bool selected = _activeBehavior.IsSelected(change.MeshId);
        bool showsAllComponents = _activeBehavior.SelectionMode is
            SelectionMode.Vertex or SelectionMode.Edge;
        if (!selected && !showsAllComponents)
        {
            return;
        }

        _activeBehavior.RefreshVisuals();
        if (selected && !_activeBehavior.IsTransforming)
        {
            RefreshGizmo();
        }
    }

    private void RefreshVisuals()
    {
        _activeBehavior.RefreshVisuals();
        RefreshGizmo();
    }

    private void RefreshGizmo()
    {
        if (_editorVisuals is null)
        {
            return;
        }

        TransformSpace space = CurrentSpace;
        if (!_activeBehavior.TryGetPivot(space, out Transform3D pivot))
        {
            _editorVisuals.HideTransformGizmos();
            return;
        }

        _editorVisuals.ShowTransformGizmos(pivot, space);
    }

    public void RefreshTransformSpace()
    {
        if (_activeBehavior.SelectionMode != SelectionMode.Object && !_activeBehavior.IsTransforming)
        {
            RefreshGizmo();
        }
    }

    private void OnTransformBegin(Transform3D pivotTransform)
    {
        _activeBehavior.ClearHover();
        _activeBehavior.BeginTransform(pivotTransform, CurrentSpace);
    }

    private void OnTransformChanged(Transform3D pivotTransform)
    {
        _activeBehavior.UpdateTransform(pivotTransform);
    }

    private void OnTransformEnd()
    {
        _activeBehavior.EndTransform();
        RefreshVisuals();
    }

    private void OnTransformCanceled()
    {
        _activeBehavior.CancelTransform();
        RefreshVisuals();
    }
}
