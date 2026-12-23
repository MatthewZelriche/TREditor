using System;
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

    public override string Name => "Bevel";
    public override SelectionMode SupportedModes => SelectionMode.Edge;

    public override Control CreateSettingsPanel()
    {
        _settings = new BevelSettings();
        _settings.PreviewChanged += UpdatePreview;
        _settings.ApplyRequested += ApplyPreview;
        return _settings;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        _settings.PreviewChanged -= UpdatePreview;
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
        return new BevelPreviewSession(targets, widthLimit, error);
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
        RebuildPreview(_settings.Options);
    }

    protected override void ApplyPreview()
    {
        if (_settings.CanApply && Visit.Recording is not null)
        {
            Session.Commands.Execute(new BevelEdgesCommand(Session.Document, tools, Visit));
        }
    }

    protected override void RollbackPreview()
    {
        if (Visit.RollbackRecording())
        {
            RestoreDisplay();
        }
    }

    private void UpdatePreview(BevelOptions options)
    {
        RebuildPreview(options);
        RefreshPreviewOverlays();
    }

    private void RebuildPreview(BevelOptions options)
    {
        BevelPreviewSession visit = Visit;
        if (visit.SelectionError is not null || visit.Recording?.Options == options)
        {
            return;
        }

        bool hadPreview = visit.RollbackRecording();
        visit.Options = options;
        string? error = BevelRecording.TryBegin(visit.Targets, options, out BevelRecording? candidate);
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
    string? selectionError
) : InteractivePreviewSession
{
    public BevelTarget[] Targets { get; } = targets;
    public float WidthLimit { get; } = widthLimit;
    public string? SelectionError { get; } = selectionError;
    public BevelOptions Options { get; set; } = BevelOptions.Default;
    public BevelRecording? Recording { get; set; }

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
