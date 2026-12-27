using System.Diagnostics;
using Godot;
using TREditor.Mesh;
using TREditor.Utils;

class PrimitiveTool : ToolBase
{
    private enum CreationState
    {
        Ready,
        SizingBase,
        SizingHeight,
    }

    private const string SettingsPanelPath =
        "res://src/ui/tool_settings_panels/PrimitiveToolSettings.tscn";
    private const float MinimumDimension = 0.001f;

    // App-level Services.
    private readonly Document _document;
    private readonly CommandStack _commands;
    private readonly PickingService _picking;
    private readonly EditorVisualService _editorVisuals;

    private PrimitiveToolOptions _options = PrimitiveToolOptions.Default;
    private PrimitiveToolSettings? _settingsPanel;
    private CreationState _state;
    private Vector3 _baseAnchor;
    private Vector3 _baseEnd;
    private Vector3 _baseCenter;
    private Vector3 _surfaceNormal;
    private Vector2 _boxBaseSize;
    private float _cylinderRadius;
    private Vector3 _heightPlanePosition;
    private Vector3 _heightPlaneNormal;
    private float _signedHeight;
    private bool _hasValidBase;
    private bool _hasValidHeight;

    public override string Name => AppActions.CreatePrimitive.DisplayName;
    public override SelectionMode SupportedModes => AppActions.CreatePrimitive.Modes;
    internal override KeybindAction Shortcut => AppActions.CreatePrimitive;
    internal override bool HasLiveEdit => _state != CreationState.Ready;

    public PrimitiveTool(
        Document document,
        CommandStack commands,
        PickingService picking,
        EditorVisualService editorVisuals
    )
    {
        _document = document;
        _commands = commands;
        _picking = picking;
        _editorVisuals = editorVisuals;
    }

    public override Control CreateSettingsPanel()
    {
        Debug.Assert(_settingsPanel is null);

        PackedScene scene = GD.Load<PackedScene>(SettingsPanelPath);
        PrimitiveToolSettings settingsPanel = scene.Instantiate<PrimitiveToolSettings>();
        settingsPanel.SetOptions(_options);
        settingsPanel.SettingsChanged += OnSettingsChanged;
        _settingsPanel = settingsPanel;
        return settingsPanel;
    }

    public override void DetachSettingsPanel(Control settingsPanel)
    {
        PrimitiveToolSettings primitiveSettings = (PrimitiveToolSettings)settingsPanel;
        Debug.Assert(ReferenceEquals(_settingsPanel, primitiveSettings));

        primitiveSettings.SettingsChanged -= OnSettingsChanged;
        _settingsPanel = null;
    }

    protected override void OnDeactivate()
    {
        ResetCreation();
    }

    internal override bool TryHandleAppKeyInput(InputEventKey key, Control? focus)
    {
        if (HasLiveEdit && key is { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            ResetCreation();
            return true;
        }
        return false;
    }

    protected override void OnViewportInputReceived(ViewportInputEvent @event)
    {
        if (@event.InputEvent is InputEventKey key && TryHandleAppKeyInput(key, null))
        {
            return;
        }
        if (@event.Ray is not { } ray)
        {
            return;
        }

        if (@event.InputEvent is InputEventMouseMotion)
        {
            UpdatePreview(ray);
            return;
        }

        if (
            @event.InputEvent
            is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
        )
        {
            return;
        }

        switch (_state)
        {
            case CreationState.Ready:
                BeginBase(ray);
                break;
            case CreationState.SizingBase:
                LockBase(ray);
                break;
            case CreationState.SizingHeight:
                CompleteCreation(ray);
                break;
        }
    }

    private void BeginBase(Ray ray)
    {
        HitResult? surfaceHit = _picking.PickObject(ray) is { } objectHit
            ? new HitResult(objectHit.Position, objectHit.Normal, objectHit.Distance)
            : RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up);
        if (surfaceHit is not { } hit)
        {
            return;
        }

        _baseAnchor = SnapHorizontalPosition(hit.Position);
        _baseEnd = _baseAnchor;
        _surfaceNormal = hit.Normal;
        _state = CreationState.SizingBase;
        _hasValidBase = false;
        _editorVisuals.ClearMeshGhost();
    }

    private void LockBase(Ray ray)
    {
        UpdateBase(ray);
        if (!_hasValidBase)
        {
            return;
        }

        // Primitive geometry is still aligned to world Y, so placement currently assumes that
        // the selected surface is horizontal.
        Vector3 heightPlaneNormal =
            ray.Direction - _surfaceNormal * ray.Direction.Dot(_surfaceNormal);

        // Height dragging currently has no fallback when the camera looks directly along the
        // selected surface normal.
        if (heightPlaneNormal.LengthSquared() <= Mathf.Epsilon * Mathf.Epsilon)
        {
            return;
        }

        _heightPlanePosition = _baseEnd;
        _heightPlaneNormal = heightPlaneNormal.Normalized();
        _signedHeight = 0f;
        _hasValidHeight = false;
        _state = CreationState.SizingHeight;
        _editorVisuals.ClearMeshGhost();
    }

    private void CompleteCreation(Ray ray)
    {
        UpdateHeight(ray);
        if (!_hasValidHeight)
        {
            return;
        }

        HalfEdgeMesh mesh = CreateMesh(Mathf.Abs(_signedHeight));
        _commands.Execute(new AddMeshCommand(_document, mesh, CreateMeshTransform()));
        ResetCreation();
    }

    private void UpdatePreview(Ray ray)
    {
        switch (_state)
        {
            case CreationState.SizingBase:
                UpdateBase(ray);
                break;
            case CreationState.SizingHeight:
                UpdateHeight(ray);
                break;
        }
    }

    private void UpdateBase(Ray ray)
    {
        if (RayGeometry.IntersectRayPlane(ray, _baseAnchor, _surfaceNormal) is not { } hit)
        {
            return;
        }

        _baseEnd = SnapHorizontalPosition(hit.Position);
        SetBaseShape();
        ShowBasePreview();
    }

    private void SetBaseShape()
    {
        Vector3 offset = _baseEnd - _baseAnchor;
        _boxBaseSize = new Vector2(Mathf.Abs(offset.X), Mathf.Abs(offset.Z));
        _cylinderRadius = new Vector2(offset.X, offset.Z).Length();
        _baseCenter = _options.Primitive switch
        {
            PrimitiveKind.Box => (_baseAnchor + _baseEnd) / 2f,
            PrimitiveKind.Cylinder => _baseAnchor,
            _ => throw new UnreachableException(),
        };
        _hasValidBase = HasValidBase();
    }

    private void ShowBasePreview()
    {
        if (!_hasValidBase)
        {
            _editorVisuals.ClearMeshGhost();
            return;
        }

        using HalfEdgeMesh previewMesh = CreateMesh(1f);
        Transform3D transform = new(Basis.Identity, _baseCenter);
        _editorVisuals.CreatePlanarWireGhost(previewMesh, transform);
    }

    private void UpdateHeight(Ray ray)
    {
        if (
            RayGeometry.IntersectRayPlane(ray, _heightPlanePosition, _heightPlaneNormal)
            is not { } hit
        )
        {
            return;
        }

        _signedHeight = SnapDistance(
            (hit.Position - _heightPlanePosition).Dot(_surfaceNormal)
        );
        _hasValidHeight = _hasValidBase && Mathf.Abs(_signedHeight) >= MinimumDimension;
        if (!_hasValidHeight)
        {
            _editorVisuals.ClearMeshGhost();
            return;
        }

        using HalfEdgeMesh previewMesh = CreateMesh(Mathf.Abs(_signedHeight));
        _editorVisuals.CreateMeshGhost(previewMesh, CreateMeshTransform());
    }

    private bool HasValidBase()
    {
        return _options.Primitive switch
        {
            PrimitiveKind.Box => _boxBaseSize.X >= MinimumDimension
                && _boxBaseSize.Y >= MinimumDimension,
            PrimitiveKind.Cylinder => _cylinderRadius >= MinimumDimension,
            _ => throw new UnreachableException(),
        };
    }

    private HalfEdgeMesh CreateMesh(float height)
    {
        return _options.Primitive switch
        {
            PrimitiveKind.Box => PrimitiveMeshFactory.CreateBox(
                new BoxDescription(new Vector3(_boxBaseSize.X, height, _boxBaseSize.Y))
            ),
            PrimitiveKind.Cylinder => PrimitiveMeshFactory.CreateCylinder(
                new CylinderDescription(_cylinderRadius, height, _options.Cylinder.RadialSegments)
            ),
            _ => throw new UnreachableException(),
        };
    }

    private Transform3D CreateMeshTransform()
    {
        Vector3 center = _baseCenter + Vector3.Up * (_signedHeight / 2f);
        return new Transform3D(Basis.Identity, center);
    }

    private static Vector3 SnapHorizontalPosition(Vector3 position)
    {
        if (GlobalSettings.GridSnapSize is not { } snap)
        {
            return position;
        }

        return new Vector3(
            Mathf.Snapped(position.X, snap),
            position.Y,
            Mathf.Snapped(position.Z, snap)
        );
    }

    private static float SnapDistance(float distance)
    {
        return GlobalSettings.GridSnapSize is { } snap
            ? Mathf.Snapped(distance, snap)
            : distance;
    }

    private void ResetCreation()
    {
        _editorVisuals.ClearMeshGhost();
        _state = CreationState.Ready;
        _hasValidBase = false;
        _hasValidHeight = false;
    }

    private void OnSettingsChanged(PrimitiveToolOptions options)
    {
        _options = options;
        if (_state == CreationState.SizingBase)
        {
            SetBaseShape();
            ShowBasePreview();
        }
        else if (_state == CreationState.SizingHeight)
        {
            SetBaseShape();
            if (_hasValidBase && _hasValidHeight)
            {
                using HalfEdgeMesh previewMesh = CreateMesh(Mathf.Abs(_signedHeight));
                _editorVisuals.CreateMeshGhost(previewMesh, CreateMeshTransform());
            }
            else
            {
                _editorVisuals.ClearMeshGhost();
            }
        }
    }
}
