using System;
using System.Collections.Generic;
using Godot;

class TransformTool : ToolBase
{
    private readonly Document _document;
    private readonly CommandStack _commands;
    private readonly SelectionState _selection;
    private readonly EditorVisualService? _editorVisuals;
    private readonly DocumentSceneSynchronizer? _scene;
    private readonly Dictionary<SelectionMode, SelectionTransformBehavior> _behaviors;
    private SelectionTransformBehavior _activeBehavior;
    private ExtrusionPreview? _extrusion;

    public override string Name => AppActions.Transform.DisplayName;
    public override SelectionMode SupportedModes => AppActions.Transform.Modes;
    internal override KeybindAction Shortcut => AppActions.Transform;
    public TransformMode Mode { get; private set; } = TransformMode.Translate;
    internal override bool HasLiveEdit => _extrusion is not null || _activeBehavior.IsTransforming;
    private bool IsShiftDrag => _extrusion is not null || _activeBehavior.IsShiftDrag;
    private TransformSpace CurrentSpace =>
        _activeBehavior.SelectionMode == SelectionMode.Object
            ? TransformSpace.World
            : GlobalSettings.ComponentTransformSpace;

    public TransformTool(
        Document document,
        CommandStack commands,
        SelectionState selection,
        DocumentSceneSynchronizer scene,
        EditorVisualService editorVisuals
    )
    {
        _document = document;
        _commands = commands;
        _selection = selection;
        _editorVisuals = editorVisuals;
        _scene = scene;
        _behaviors = CreateBehaviors(document, commands, selection, scene.Picking, editorVisuals);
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
        _commands = commands;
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

        CancelTransform();
        _activeBehavior.ClearHover();
        _editorVisuals?.HideTransformGizmos();
        _editorVisuals?.ClearComponentHighlights();
    }

    protected override void OnCameraLookStarted() => _activeBehavior.ClearHover();

    protected override void OnViewportMouseExited() => _activeBehavior.ClearHover();

    internal override bool TryHandleAppKeyInput(InputEventKey key, Control? focus)
    {
        if (key is { Keycode: Key.Escape, Pressed: true, Echo: false } && IsShiftDrag)
        {
            CancelTransform();
            RefreshVisuals();
            return true;
        }
        return false;
    }

    protected override void OnViewportInputReceived(ViewportInputEvent @event)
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

        _activeBehavior.HandleSelectionInput(@event);
    }

    private bool TrySetMode(InputEvent @event)
    {
        if (@event.IsActionPressed(AppActions.TransformRotate.Id, exactMatch: true))
        {
            SetMode(TransformMode.Rotate);
            return true;
        }

        if (@event.IsActionPressed(AppActions.TransformTranslate.Id, exactMatch: true))
        {
            SetMode(TransformMode.Translate);
            return true;
        }

        if (@event.IsActionPressed(AppActions.TransformScale.Id, exactMatch: true))
        {
            SetMode(TransformMode.Scale);
            return true;
        }

        return false;
    }

    public void SetMode(TransformMode mode)
    {
        if (HasLiveEdit || Mode == mode || !_activeBehavior.Supports(mode))
        {
            return;
        }

        Mode = mode;
        _editorVisuals?.SetTransformGizmoMode(mode);
    }

    private void OnSelectionChanged()
    {
        if (HasLiveEdit)
        {
            CancelTransform();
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
        if (change.Kind == DocumentMeshChangeKind.Surface)
        {
            return;
        }

        // Geometry and transform changes can invalidate the face pick or change which face is visible.
        if (_activeBehavior.SelectionMode == SelectionMode.Face)
        {
            _activeBehavior.ClearHover();
        }

        bool selected = _activeBehavior.IsSelected(change.MeshId);
        if (
            _activeBehavior.SelectionMode == SelectionMode.Vertex
            || (selected && _activeBehavior.SelectionMode != SelectionMode.Edge)
        )
        {
            _activeBehavior.RefreshVisuals();
        }
        if (selected && !HasLiveEdit)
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
        if (_activeBehavior.SelectionMode != SelectionMode.Object && !HasLiveEdit)
        {
            RefreshGizmo();
        }
    }

    internal void CancelTransform()
    {
        if (IsShiftDrag)
        {
            _editorVisuals?.CancelTransformGizmoDrag();
        }
        _extrusion?.Dispose();
        _extrusion = null;
        _activeBehavior.CancelTransform();
    }

    private void OnTransformBegin(Transform3D pivotTransform, bool shiftPressed)
    {
        _activeBehavior.ClearHover();
        if (shiftPressed && Mode == TransformMode.Translate && _scene is { } scene)
        {
            switch (_activeBehavior)
            {
                case ObjectTransformBehavior objects:
                    objects.BeginDuplicate(pivotTransform, scene);
                    return;
                case ComponentTransformBehavior components
                    when components.SelectionMode is SelectionMode.Edge or SelectionMode.Face:
                    _extrusion = new ExtrusionPreview(
                        _document,
                        scene,
                        _editorVisuals,
                        components.SelectionMode,
                        _selection.MeshSelections,
                        components.CaptureTranslation(pivotTransform, CurrentSpace)
                    );
                    return;
            }
        }
        _activeBehavior.BeginTransform(pivotTransform, CurrentSpace);
    }

    private void OnTransformChanged(Transform3D pivotTransform)
    {
        if (_extrusion is { } extrusion)
        {
            extrusion.Update(pivotTransform);
        }
        else
        {
            _activeBehavior.UpdateTransform(pivotTransform);
        }
    }

    private void OnTransformEnd(bool released)
    {
        if (_extrusion is { } extrusion)
        {
            Command? command = released ? extrusion.CreateCommand(_selection) : null;
            _extrusion = null;
            extrusion.Dispose();
            if (command is not null)
            {
                _commands.Execute(command);
            }
        }
        else if (!released && IsShiftDrag)
        {
            _activeBehavior.CancelTransform();
        }
        else
        {
            _activeBehavior.EndTransform();
        }
        RefreshVisuals();
    }

    private void OnTransformCanceled()
    {
        CancelTransform();
        RefreshVisuals();
    }
}
