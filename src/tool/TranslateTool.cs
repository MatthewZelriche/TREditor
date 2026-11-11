using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

class TransformTool : ToolBase
{
    private readonly Document _document;
    private readonly CommandStack _commands;
    private readonly SelectionState _selection;
    private readonly PickingService _picking;
    private readonly EditorVisualService? _editorVisuals;

    private readonly Dictionary<Guid, Transform3D> _transformsBeforeDrag = [];
    private Transform3D _pivotBeforeDrag;
    private bool _isTransforming;

    public override string Name => "Transform";
    public override SelectionMode SupportedModes => AllSelectionModes;
    public TransformMode Mode { get; private set; } = TransformMode.Translate;

    public TransformTool(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService editorVisuals
    )
    {
        _document = document;
        _commands = commands;
        _selection = selection;
        _picking = picking;
        _editorVisuals = editorVisuals;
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
        _picking = picking;
    }

    protected override void OnActivate()
    {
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
        RefreshGizmos();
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

        if (_isTransforming)
        {
            RestoreTransformsBeforeDrag();
            _isTransforming = false;
        }

        _editorVisuals?.HideTransformGizmos();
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

        if (
            _selection.Mode != SelectionMode.Object
            || @event.Ray is not { } ray
            || @event.InputEvent
                is not InputEventMouseButton
                {
                    ButtonIndex: MouseButton.Left,
                    Pressed: true,
                } button
            || _picking.PickObject(ray) is not { } hit
        )
        {
            return;
        }

        if (button.ShiftPressed)
        {
            AddToSelection(hit.MeshId);
        }
        else if (!IsOnlySelectedObject(hit.MeshId))
        {
            _commands.Execute(
                new SelectionChangedCommand(
                    _selection,
                    SelectionMode.Object,
                    new[] { new MeshSelectionGroup(hit.MeshId) }
                )
            );
        }

        GD.Print(
            $"Selected mesh {hit.MeshId:D} at {hit.Position} "
                + $"with normal {hit.Normal} (distance {hit.Distance:F3})."
        );
    }

    private void AddToSelection(Guid meshId)
    {
        if (IsSelected(meshId))
        {
            return;
        }

        List<MeshSelectionGroup> combined = [.. _selection.MeshSelections];
        combined.Add(new MeshSelectionGroup(meshId));
        _commands.Execute(
            new SelectionChangedCommand(_selection, SelectionMode.Object, combined)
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
        if (_isTransforming || Mode == mode)
        {
            return;
        }

        Mode = mode;
        _editorVisuals?.SetTransformGizmoMode(mode);
    }

    private void OnSelectionChanged()
    {
        if (!_isTransforming)
        {
            RefreshGizmos();
        }
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        if (!_isTransforming && IsSelected(change.MeshId))
        {
            RefreshGizmos();
        }
    }

    private void RefreshGizmos()
    {
        if (_editorVisuals is null)
        {
            return;
        }

        if (_selection.IsEmpty)
        {
            _editorVisuals.HideTransformGizmos();
            return;
        }

        _editorVisuals.ShowTransformGizmos(CalculateSelectionCentroid());
    }

    private Vector3 CalculateSelectionCentroid()
    {
        Vector3 sum = Vector3.Zero;
        int vertexCount = 0;
        foreach (MeshSelectionGroup selected in _selection.MeshSelections)
        {
            HalfEdgeMesh mesh = _document.GetMesh(selected.MeshId);
            int meshVertexCount = mesh.VertexCount;
            sum +=
                (_document.GetMeshTransform(selected.MeshId) * mesh.GetVertexCentroid())
                * meshVertexCount;
            vertexCount += meshVertexCount;
        }

        return vertexCount == 0 ? Vector3.Zero : sum / vertexCount;
    }

    private void OnTransformBegin(Transform3D pivotTransform)
    {
        _transformsBeforeDrag.Clear();
        foreach (MeshSelectionGroup selected in _selection.MeshSelections)
        {
            _transformsBeforeDrag.Add(
                selected.MeshId,
                _document.GetMeshTransform(selected.MeshId)
            );
        }

        _pivotBeforeDrag = pivotTransform;
        _isTransforming = true;
    }

    private void OnTransformChanged(Transform3D pivotTransform)
    {
        if (!_isTransforming)
        {
            return;
        }

        Transform3D delta = pivotTransform * _pivotBeforeDrag.AffineInverse();
        foreach ((Guid meshId, Transform3D before) in _transformsBeforeDrag)
        {
            _document.SetMeshTransform(meshId, delta * before);
        }
    }

    private void OnTransformEnd()
    {
        if (!_isTransforming)
        {
            return;
        }

        _isTransforming = false;
        List<MeshTransformChange> changes = [];
        foreach ((Guid meshId, Transform3D before) in _transformsBeforeDrag)
        {
            Transform3D after = _document.GetMeshTransform(meshId);
            if (!before.IsEqualApprox(after))
            {
                changes.Add(new MeshTransformChange(meshId, before, after));
            }
        }

        _transformsBeforeDrag.Clear();
        if (changes.Count > 0)
        {
            _commands.Execute(new TransformMeshCommand(_document, changes));
        }
        else
        {
            RefreshGizmos();
        }
    }

    private void OnTransformCanceled()
    {
        if (!_isTransforming)
        {
            return;
        }

        RestoreTransformsBeforeDrag();
        _isTransforming = false;
        RefreshGizmos();
    }

    private void RestoreTransformsBeforeDrag()
    {
        foreach ((Guid meshId, Transform3D transform) in _transformsBeforeDrag)
        {
            _document.SetMeshTransform(meshId, transform);
        }
        _transformsBeforeDrag.Clear();
    }

    private bool IsSelected(Guid meshId)
    {
        foreach (MeshSelectionGroup selected in _selection.MeshSelections)
        {
            if (selected.MeshId == meshId)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsOnlySelectedObject(Guid meshId)
    {
        return _selection.MeshSelections.Length == 1
            && _selection.MeshSelections[0].MeshId == meshId;
    }
}
