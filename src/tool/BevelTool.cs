using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

internal sealed class BevelTool : ToolBase
{
    private readonly Session _session;
    private readonly DocumentSceneSynchronizer _scene;
    private readonly EditorVisualService _visuals;
    private readonly EdgeTransformBehavior _selection;
    private readonly Dictionary<Guid, PreviewMesh> _preview = [];
    private BevelSettings _settings = null!;
    private BevelTarget[]? _targets;
    private BevelOptions _options = BevelOptions.Default;
    private BevelOptions? _applied;
    private BevelOptions? _previewOptions;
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
        if (_preview.Count > 0)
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
        if (_session.Commands.NextUndo is BevelEdgesCommand applied && applied.Targets == _targets)
        {
            _applied = _options = applied.Options;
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
        foreach ((Guid id, PreviewMesh preview) in _preview)
        {
            _scene.ClearGeometryPreview(id);
            preview.Dispose();
        }
        _preview.Clear();
        _previewOptions = null;
    }

    private void UpdatePreview(BevelOptions options)
    {
        if (_selectionError is not null)
        {
            return;
        }
        if (options == _applied)
        {
            ClearPreview();
            _selection.RefreshVisuals();
            _settings.SetStatus(true, null);
            return;
        }

        Dictionary<Guid, PreviewMesh> candidates = [];
        foreach (BevelTarget target in _targets!)
        {
            HalfEdgeMesh mesh = target.Original.Mesh.Copy();
            MeshRecording recording = mesh.BeginRecording();
            candidates.Add(target.Selection.MeshId, new PreviewMesh(mesh, recording));
            string? error = mesh.BevelEdges(
                target.Selection.ComponentIds.AsSpan(),
                target.Original.Transform.Basis,
                options
            );
            if (error is not null)
            {
                foreach (PreviewMesh candidate in candidates.Values)
                {
                    candidate.Dispose();
                }
                ClearPreview();
                _selection.RefreshVisuals();
                _settings.SetStatus(true, error);
                return;
            }
        }

        foreach (PreviewMesh previous in _preview.Values)
        {
            previous.Dispose();
        }
        _preview.Clear();
        Dictionary<Guid, HalfEdgeMesh> displayedMeshes = [];
        foreach ((Guid id, PreviewMesh candidate) in candidates)
        {
            _preview.Add(id, candidate);
            displayedMeshes.Add(id, candidate.Mesh);
            _scene.ShowGeometryPreview(id, candidate.Mesh);
        }
        _previewOptions = options;
        _selection.ClearHover();
        _selection.RefreshVisuals(displayedMeshes);
        _settings.SetStatus(true, null);
    }

    private BevelTarget[] CaptureTargets()
    {
        ReadOnlySpan<MeshSelectionGroup> groups = _session.Selection.MeshSelections.AsSpan();
        BevelTarget[] targets = new BevelTarget[groups.Length];
        for (int index = 0; index < groups.Length; index++)
        {
            MeshSelectionGroup group = groups[index];
            targets[index] = new BevelTarget(
                group,
                _session.Document.GetDocumentMesh(group.MeshId)
            );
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
            string? error = target.Original.Mesh.FindBevelWidthLimit(
                target.Selection.ComponentIds.AsSpan(),
                target.Original.Transform.Basis,
                out float meshLimit
            );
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
        if (options == _applied || _selectionError is not null)
        {
            return;
        }
        if (_previewOptions != options)
        {
            UpdatePreview(options);
        }
        if (_previewOptions != options)
        {
            return;
        }

        Dictionary<Guid, HalfEdgeMesh> before = [];
        Dictionary<Guid, HalfEdgeMesh> after = [];
        foreach ((Guid id, PreviewMesh preview) in _preview)
        {
            before.Add(id, _session.Document.GetMesh(id));
            preview.Recording.Commit();
            after.Add(id, preview.Mesh);
        }
        _preview.Clear();
        _previewOptions = null;
        _session.Commands.Execute(
            new BevelEdgesCommand(_session.Document, _targets!, options, before, after)
        );
    }

    private sealed record PreviewMesh(HalfEdgeMesh Mesh, MeshRecording Recording)
    {
        public void Dispose()
        {
            Recording.Dispose();
            Mesh.Dispose();
        }
    }
}
