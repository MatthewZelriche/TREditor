using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using TREditor.Mesh;

internal sealed class TextureTool(
    Session session,
    PickingService picking,
    EditorVisualService visuals,
    TextureBrowserWindow browser
) : ToolBase
{
    private readonly ViewportSelectionBehavior _selection = new(
        session.Document,
        session.Commands,
        session.Selection,
        picking,
        visuals,
        SelectionMode.Face
    );
    private TextureRect? _preview;
    private Label? _materialName;
    private int _previewRequest;

    public override string Name => "Texture";
    public override SelectionMode SupportedModes => SelectionMode.Face;
    internal override bool SettingsInline => true;

    protected override void OnActivate()
    {
        session.Selection.Changed += OnSelectionChanged;
        session.Document.MeshChanged += OnMeshChanged;
        browser.Chosen += OnTextureChosen;
        browser.Catalog.Rescanned += RefreshPreview;
        _selection.RefreshVisuals();
        RefreshPreview();
    }

    protected override void OnDeactivate()
    {
        session.Selection.Changed -= OnSelectionChanged;
        session.Document.MeshChanged -= OnMeshChanged;
        browser.Chosen -= OnTextureChosen;
        browser.Catalog.Rescanned -= RefreshPreview;
        browser.Hide();
        _selection.ClearHover();
        visuals.ClearComponentHighlights();
    }

    protected override void OnCameraLookStarted() => _selection.ClearHover();

    protected override void OnViewportMouseExited() => _selection.ClearHover();

    protected override void OnViewportInputReceived(ViewportInputEvent input)
    {
        if (browser.Visible)
        {
            return;
        }

        if (
            input.InputEvent is InputEventMouseButton
            {
                ButtonIndex: MouseButton.Left,
                Pressed: true,
                CtrlPressed: true,
                ShiftPressed: false,
                AltPressed: false,
                MetaPressed: false,
            }
        )
        {
            input.SourceViewport?.SetInputAsHandled();
            ApplyMaterialToSelection();
            return;
        }

        _selection.HandleSelectionInput(input);
    }

    private void ApplyMaterialToSelection()
    {
        if (
            session.Selection.MeshSelections.IsEmpty
            || session.ActiveTextureKey is not { } key
            || !browser.Thumbnails.IsReady(key)
        )
        {
            return;
        }

        Document document = session.Document;
        uint materialId = document.Materials.GetOrAddId(key);
        List<MeshSelectionGroup> targets = [];
        foreach (MeshSelectionGroup group in session.Selection.MeshSelections)
        {
            HalfEdgeMesh mesh = document.GetMesh(group.MeshId);
            if (group.ComponentIds.Any(id => mesh.GetFaceMaterialId(new FaceID(id)) != materialId))
            {
                targets.Add(group);
            }
        }
        if (targets.Count > 0)
        {
            session.Commands.Execute(
                new ApplyFaceMaterialCommand(document, [.. targets], materialId)
            );
        }
    }

    private void OnSelectionChanged()
    {
        _selection.ClearHover();
        _selection.RefreshVisuals();
    }

    private void OnMeshChanged(DocumentMeshChange change)
    {
        if (change.Kind == DocumentMeshChangeKind.Surface)
        {
            return;
        }
        _selection.ClearHover();
        if (_selection.IsSelected(change.MeshId))
        {
            _selection.RefreshVisuals();
        }
    }

    public override Control CreateSettingsPanel()
    {
        MarginContainer inset = new() { Name = "TextureSettings" };
        inset.AddThemeConstantOverride("margin_left", 8);
        inset.AddThemeConstantOverride("margin_right", 8);
        inset.AddThemeConstantOverride("margin_bottom", 6);
        VBoxContainer panel = new() { Name = "Controls" };
        inset.AddChild(panel);

        _preview = new TextureRect
        {
            Name = "MaterialPreview",
            CustomMinimumSize = new Vector2(104, 104),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddChild(_preview);
        _materialName = new Label
        {
            Name = "MaterialName",
            HorizontalAlignment = HorizontalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        panel.AddChild(_materialName);
        Button browse = new() { Name = "BrowseTextures", Text = "Browse Textures…" };
        browse.Pressed += () =>
        {
            _selection.ClearHover();
            browser.Open(() => session.ActiveTextureKey);
        };
        panel.AddChild(browse);
        panel.AddChild(
            new CheckBox
            {
                Name = "TreatFacesAsOne",
                Text = "Treat Faces as One",
                Disabled = true,
                FocusMode = Control.FocusModeEnum.None,
            }
        );
        return inset;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        _previewRequest++;
        _preview = null;
        _materialName = null;
    }

    private void OnTextureChosen(string key)
    {
        session.ActiveTextureKey = key;
        RefreshPreview();
    }

    private async void RefreshPreview()
    {
        if (_preview is not { } preview || _materialName is not { } label)
        {
            return;
        }

        int request = ++_previewRequest;
        string? key = session.ActiveTextureKey;
        preview.Texture = null;
        preview.Hide();
        label.Text = key is null ? "No texture selected" : Path.GetFileName(key);
        label.TooltipText = key ?? string.Empty;

        Texture2D? texture = null;
        if (key is null)
        {
            foreach (string candidate in browser.Catalog.Entries.Keys)
            {
                texture = await browser.Thumbnails.GetAsync(candidate);
                if (request != _previewRequest)
                {
                    return;
                }
                if (texture is not null)
                {
                    session.ActiveTextureKey = key = candidate;
                    browser.HighlightInitialTexture(key);
                    break;
                }
            }
        }
        else
        {
            texture = await browser.Thumbnails.GetAsync(key);
        }

        if (request != _previewRequest || key is null)
        {
            return;
        }

        string filename = Path.GetFileName(key);
        label.Text = texture is null ? $"{filename} (unavailable)" : filename;
        label.TooltipText = key;
        preview.Texture = texture;
        preview.Visible = texture is not null;
    }
}
