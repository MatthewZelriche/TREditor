using System;
using Godot;
using TREditor.Mesh;

internal sealed class BevelTool : ToolBase
{
    private readonly Session _session;
    private readonly DocumentSceneSynchronizer _scene;
    private readonly EditorVisualService _visuals;
    private readonly EdgeTransformBehavior _selection;
    private BevelSettings _settings = null!;
    private BevelTarget[]? _targets;
    private BevelOptions _options = BevelOptions.Default;
    private BevelEdgesCommand? _applied;
    private BevelRecording? _preview;
    private float _widthLimit;
    private string? _selectionError;
    private bool _selectedMeshChanged;

    public override string Name => "Bevel";
    public override SelectionMode SupportedModes => SelectionMode.Edge;

    public BevelTool(Session session, DocumentSceneSynchronizer scene, EditorVisualService visuals)
    {
        _session = session;
        _scene = scene;
        _visuals = visuals;
        _selection = new(
            session.Document,
            session.Commands,
            session.Selection,
            scene.Picking,
            visuals
        );
    }

    public override Control CreateSettingsPanel()
    {
        _settings = new BevelSettings();
        _settings.PreviewChanged += UpdatePreview;
        _settings.CommitRequested += Commit;
        return _settings;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        _settings.PreviewChanged -= UpdatePreview;
        _settings.CommitRequested -= Commit;
        _settings = null!;
    }

    protected override void OnActivate()
    {
        _session.Selection.Changed += OnSelectionChanged;
        _session.Document.MeshChanged += OnMeshChanged;
        _session.Commands.Changed += OnHistoryChanged;
        CancelPreview();
    }

    protected override void OnDeactivate()
    {
        _session.Selection.Changed -= OnSelectionChanged;
        _session.Document.MeshChanged -= OnMeshChanged;
        _session.Commands.Changed -= OnHistoryChanged;
        ClearPreview();
        _targets = null;
        _applied = null;
        _selectedMeshChanged = false;
        _selection.ClearHover();
        _visuals.ClearComponentHighlights();
    }

    protected override void OnViewportInputReceived(ViewportInputEvent input)
    {
        if (_preview is not null)
        {
            if (
                input.InputEvent
                is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
            )
            {
                return;
            }
            CancelPreview();
        }
        _selection.HandleSelectionInput(input);
    }

    internal override bool TryHandleAppKeyInput(InputEventKey key, Control? focus)
    {
        if (key is { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            CancelPreview();
            return true;
        }
        return false;
    }

    private void OnSelectionChanged()
    {
        if (_session.Selection.Mode != SelectionMode.Edge)
        {
            return;
        }
        ClearPreview();
        _targets = null;
        _applied = null;
        _selectedMeshChanged = false;
        CancelPreview();
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        ClearPreview();
        _selectedMeshChanged |= _selection.IsSelected(change.MeshId);
        if (_session.Selection.Mode == SelectionMode.Edge)
        {
            _selection.RefreshVisuals();
        }
    }

    private void OnHistoryChanged()
    {
        ClearPreview();
        if (_session.Commands.NextUndo is BevelEdgesCommand applied && applied.Targets == _targets)
        {
            _applied = applied;
            _options = applied.Options;
        }
        else
        {
            if (_session.Commands.NextRedo is BevelEdgesCommand redo && redo.Targets == _targets)
            {
                _options = redo.Options;
            }
            else if (_selectedMeshChanged || _applied is not null)
            {
                _targets = null;
            }
            _applied = null;
        }
        _selectedMeshChanged = false;
        CancelPreview();
    }

    private void CancelPreview()
    {
        ClearPreview();
        _selection.ClearHover();
        _selection.RefreshVisuals();
        if (_targets is null)
        {
            _targets = CaptureTargets();
            _selectionError = FindWidthLimit(_targets, out _widthLimit);
        }
        _settings.SetOptions(_options, _widthLimit);
        _settings.SetStatus(_selectionError is null, _selectionError);
    }

    private void ClearPreview()
    {
        if (_preview is null)
        {
            return;
        }
        _preview.Dispose();
        _preview = null;
        RestoreCommittedGeometry(refreshDisplay: true);
    }

    private void RestoreCommittedGeometry(bool refreshDisplay)
    {
        _applied?.RestoreGeometry();
        if (!refreshDisplay)
        {
            return;
        }
        _scene.Picking.ComponentPickingEnabled = true;
        foreach (BevelTarget target in _targets!)
        {
            _scene.ClearGeometryPreview(target.MeshId);
        }
    }

    internal void RollbackPreview()
    {
        if (_preview is not null)
        {
            CancelPreview();
        }
    }

    internal void WithCommittedGeometry(Action action)
    {
        BevelOptions? options = _preview?.Options;
        RollbackPreview();
        try
        {
            action();
        }
        finally
        {
            if (options is { } previewOptions)
            {
                _settings.SetOptions(previewOptions, _widthLimit);
                UpdatePreview(previewOptions);
            }
        }
    }

    private void UpdatePreview(BevelOptions options)
    {
        if (_selectionError is not null)
        {
            return;
        }
        if (options == _applied?.Options)
        {
            ClearPreview();
            _selection.RefreshVisuals();
            _settings.SetStatus(true, null);
            return;
        }

        bool hadPreview = _preview is not null;
        if (hadPreview)
        {
            _preview!.Dispose();
            _preview = null;
        }
        else
        {
            _applied?.RevertGeometry();
        }

        string? error;
        try
        {
            error = BevelRecording.TryBegin(_targets!, options, out _preview);
        }
        finally
        {
            if (_preview is null)
            {
                RestoreCommittedGeometry(refreshDisplay: hadPreview);
                if (hadPreview)
                {
                    _selection.RefreshVisuals();
                }
            }
        }
        if (error is not null)
        {
            _settings.SetStatus(true, error);
            return;
        }

        _scene.Picking.ComponentPickingEnabled = false;
        foreach (BevelTarget target in _targets!)
        {
            _scene.ShowGeometryPreview(target.MeshId, target.Mesh);
        }
        _selection.ClearHover();
        _visuals.ShowMeshEdges(_session.Document);
        _settings.SetStatus(true, null);
    }

    private BevelTarget[] CaptureTargets()
    {
        ReadOnlySpan<MeshSelectionGroup> groups = _session.Selection.MeshSelections.AsSpan();
        BevelTarget[] targets = new BevelTarget[groups.Length];
        for (int index = 0; index < groups.Length; index++)
        {
            MeshSelectionGroup group = groups[index];
            DocumentMesh mesh = _session.Document.GetDocumentMesh(group.MeshId);
            targets[index] = new BevelTarget(group, mesh.Mesh, mesh.Transform.Basis);
        }
        return targets;
    }

    private static string? FindWidthLimit(BevelTarget[] targets, out float limit)
    {
        limit = (float)BevelOptions.MinWidth;
        if (targets.Length == 0)
        {
            return "Select at least one edge.";
        }

        float smallestLimit = float.PositiveInfinity;
        foreach (BevelTarget target in targets)
        {
            string? error = target.FindWidthLimit(out float meshLimit);
            if (error is not null)
            {
                return error;
            }
            smallestLimit = MathF.Min(smallestLimit, meshLimit);
        }
        limit = smallestLimit;
        return null;
    }

    private void Commit(BevelOptions options)
    {
        if (options == _applied?.Options || _selectionError is not null)
        {
            return;
        }
        if (_preview?.Options != options)
        {
            UpdatePreview(options);
        }
        if (_preview?.Options != options)
        {
            return;
        }

        MeshPatch[] patches = _preview.Commit();
        _preview = null;
        _scene.Picking.ComponentPickingEnabled = true;
        _session.Commands.Execute(
            new BevelEdgesCommand(_session.Document, _targets!, options, _applied, patches)
        );
    }
}
