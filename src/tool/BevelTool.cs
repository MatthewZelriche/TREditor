using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

internal sealed class BevelTool(
    Session session,
    DocumentSceneSynchronizer scene,
    EditorVisualService visuals,
    ToolController tools
) : InteractivePreviewTool(session, visuals)
{
    private BevelSettings _settings = null!;
    private BevelPreviewSession Visit => (BevelPreviewSession)PreviewSession;

    public override string Name => AppActions.Bevel.DisplayName;
    public override SelectionMode SupportedModes => AppActions.Bevel.Modes;
    internal override KeybindAction Shortcut => AppActions.Bevel;
    internal override string? NextUndoName => Visit.CanUndo ? "Bevel Settings" : null;
    internal override string? NextRedoName => Visit.CanRedo ? "Bevel Settings" : null;

    public override Control CreateSettingsPanel()
    {
        _settings = new BevelSettings();
        _settings.PreviewChanged += UpdatePreview;
        _settings.OptionsEdited += RecordOptions;
        _settings.ApplyRequested += ApplyPreview;
        return _settings;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        _settings.PreviewChanged -= UpdatePreview;
        _settings.OptionsEdited -= RecordOptions;
        _settings.ApplyRequested -= ApplyPreview;
        _settings = null!;
    }

    protected override InteractivePreviewSession CreatePreviewSession()
    {
        ReadOnlySpan<MeshSelectionGroup> groups = Session.Selection.MeshSelections.AsSpan();
        BevelTarget[] targets = new BevelTarget[groups.Length];
        for (int index = 0; index < targets.Length; index++)
        {
            MeshSelectionGroup group = groups[index];
            DocumentMesh mesh = Session.Document.GetDocumentMesh(group.MeshId);
            targets[index] = new BevelTarget(group, mesh.Mesh, mesh.Transform.Basis);
        }
        string? error = FindWidthLimit(targets, out float widthLimit);
        BevelOptions initialOptions = BevelOptions.Default(widthLimit, GlobalSettings.GridSnapSize);
        return new BevelPreviewSession(targets, widthLimit, error, initialOptions);
    }

    protected override void OnPreviewActivated()
    {
        BevelPreviewSession visit = Visit;
        _settings.SetOptions(visit.Options, visit.WidthLimit);
        if (visit.SelectionError is { } error)
        {
            _settings.SetStatus(editable: false, canApply: false, error);
            return;
        }
        RebuildPreview(visit.Options);
    }

    protected override void ApplyPreview()
    {
        if (_settings.CanApply && Visit.Recording is { } recording)
        {
            RecordOptions(recording.Options);
            Session.Commands.Execute(new BevelEdgesCommand(Session.Document, tools, this, Visit));
        }
    }

    internal override SelectionState.Snapshot GetAppliedSelection(
        InteractivePreviewSession visit,
        SelectionState.Snapshot originalSelection
    ) => originalSelection;

    internal override bool TryUndoPreview() => TryMoveHistory(-1);

    internal override bool TryRedoPreview() => TryMoveHistory(1);

    private bool TryMoveHistory(int offset)
    {
        BevelPreviewSession visit = Visit;
        if (!visit.TryMoveHistory(offset))
        {
            return false;
        }
        _settings.SetOptions(visit.Options, visit.WidthLimit);
        UpdatePreview(visit.Options);
        return true;
    }

    private void RecordOptions(BevelOptions options)
    {
        if (Visit.RecordOptions(options))
        {
            Session.Commands.OnHistoryAdded();
        }
    }

    protected override void RollbackPreview()
    {
        if (Visit.RollbackRecording())
        {
            RestoreDisplay();
        }
    }

    private void UpdatePreview(BevelOptions options) => RebuildPreview(options);

    private void RebuildPreview(BevelOptions options)
    {
        BevelPreviewSession visit = Visit;
        if (visit.SelectionError is not null || visit.Recording?.Options == options)
        {
            return;
        }

        bool hadPreview = visit.RollbackRecording();
        string? error = BevelRecording.TryBegin(
            visit.Targets,
            options,
            out BevelRecording? candidate
        );
        visit.Recording = candidate;
        if (candidate is not null)
        {
            foreach (BevelTarget target in visit.Targets)
            {
                scene.ShowGeometryPreview(target.MeshId, target.Mesh);
            }
        }
        else if (hadPreview)
        {
            RestoreDisplay();
        }
        _settings.SetStatus(editable: true, canApply: candidate is not null, error);
    }

    private void RestoreDisplay()
    {
        foreach (BevelTarget target in Visit.Targets)
        {
            scene.ClearGeometryPreview(target.MeshId);
        }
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
            if (target.FindWidthLimit(out float meshLimit) is { } error)
            {
                return error;
            }
            smallestLimit = MathF.Min(smallestLimit, meshLimit);
        }
        limit = smallestLimit;
        return null;
    }
}

internal sealed class BevelPreviewSession(
    BevelTarget[] targets,
    float widthLimit,
    string? selectionError,
    BevelOptions initialOptions
) : InteractivePreviewSession
{
    private readonly List<BevelOptions> _history = [initialOptions];
    private int _start;
    private int _cursor;

    public BevelTarget[] Targets { get; } = targets;
    public float WidthLimit { get; } = widthLimit;
    public string? SelectionError { get; } = selectionError;
    public BevelOptions Options => _history[_cursor];
    public int HistoryPosition => _start + _cursor;
    public bool CanUndo => _cursor > 0;
    public bool CanRedo => _cursor < _history.Count - 1;
    public BevelRecording? Recording { get; set; }

    internal override int HistoryCount => _history.Count - 1;

    public bool RecordOptions(BevelOptions options)
    {
        if (options == Options)
        {
            return false;
        }
        DiscardRedo();
        _history.Add(options);
        _cursor++;
        return true;
    }

    public bool TryMoveHistory(int offset)
    {
        int next = _cursor + offset;
        if (next < 0 || next >= _history.Count)
        {
            return false;
        }
        _cursor = next;
        return true;
    }

    public void RestoreHistoryPosition(int historyPosition) => _cursor = historyPosition - _start;

    internal override void MoveToHistoryStart() => _cursor = 0;

    internal override void DiscardRedo() =>
        _history.RemoveRange(_cursor + 1, _history.Count - _cursor - 1);

    internal override bool TrimOldestUndo()
    {
        if (!CanUndo)
        {
            return false;
        }
        _history.RemoveAt(0);
        _start++;
        _cursor--;
        return true;
    }

    internal override void ClearHistory()
    {
        BevelOptions options = Options;
        _history.Clear();
        _history.Add(options);
        _start += _cursor;
        _cursor = 0;
    }

    public bool RollbackRecording()
    {
        if (Recording is null)
        {
            return false;
        }
        Recording.Dispose();
        Recording = null;
        return true;
    }

    public MeshPatch[] CommitRecording()
    {
        MeshPatch[] patches = Recording!.Commit();
        Recording = null;
        return patches;
    }
}
