using System;
using System.Diagnostics;
using Godot;
using TREditor.Mesh;
using TREditor.Utils;

internal sealed class PrimitiveTool(
    Session session,
    PickingService picking,
    EditorVisualService visuals,
    ToolController tools
) : InteractivePreviewTool(session, visuals)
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

    private PrimitiveToolOptions _options = PrimitiveToolOptions.Default;
    private PrimitiveToolSettings? _settingsPanel;
    private PrimitivePreviewSession Visit => (PrimitivePreviewSession)PreviewSession;

    public override string Name => AppActions.CreatePrimitive.DisplayName;
    public override SelectionMode SupportedModes => AppActions.CreatePrimitive.Modes;
    internal override KeybindAction Shortcut => AppActions.CreatePrimitive;

    public override Control CreateSettingsPanel()
    {
        Debug.Assert(_settingsPanel is null);

        PackedScene scene = GD.Load<PackedScene>(SettingsPanelPath);
        PrimitiveToolSettings settingsPanel = scene.Instantiate<PrimitiveToolSettings>();
        settingsPanel.SetOptions(Visit.Placement.Options);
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

    protected override InteractivePreviewSession CreatePreviewSession() =>
        new PrimitivePreviewSession(_options);

    protected override void OnPreviewActivated() => ShowPreview();

    protected override void RollbackPreview() => Visuals.ClearMeshGhost();

    protected override void ApplyPreview()
    {
        if (Visit.Placement.CanApply)
        {
            Session.Commands.Execute(
                new CreatePrimitiveCommand(Session.Document, tools, this, Visit)
            );
        }
    }

    internal override SelectionState.Snapshot GetAppliedSelection(
        InteractivePreviewSession visit,
        SelectionState.Snapshot originalSelection
    )
    {
        Guid meshId = ((PrimitivePreviewSession)visit).AppliedMeshId;
        return new SelectionState.Snapshot(SelectionMode.Object, [new MeshSelectionGroup(meshId)]);
    }

    protected override void OnViewportInputReceived(ViewportInputEvent @event)
    {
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

        switch (Visit.Placement.State)
        {
            case CreationState.Ready:
                BeginBase(ray);
                break;
            case CreationState.SizingBase:
                LockBase(ray);
                break;
            case CreationState.SizingHeight:
                UpdateHeight(ray);
                ApplyPreview();
                break;
        }
    }

    private void BeginBase(Ray ray)
    {
        HitResult? surfaceHit = picking.PickObject(ray) is { } objectHit
            ? new HitResult(objectHit.Position, objectHit.Normal, objectHit.Distance)
            : RayGeometry.IntersectRayPlane(ray, Vector3.Zero, Vector3.Up);
        if (surfaceHit is not { } hit)
        {
            return;
        }

        ref Placement placement = ref Visit.Placement;
        placement.BaseAnchor = SnapHorizontalPosition(hit.Position);
        placement.BaseEnd = placement.BaseAnchor;
        placement.SurfaceNormal = hit.Normal;
        placement.State = CreationState.SizingBase;
    }

    private void LockBase(Ray ray)
    {
        UpdateBase(ray);
        ref Placement placement = ref Visit.Placement;
        if (!placement.HasValidBase)
        {
            return;
        }

        // Primitive geometry is still aligned to world Y, so placement currently assumes that
        // the selected surface is horizontal.
        Vector3 surfaceNormal = placement.SurfaceNormal;
        Vector3 heightPlaneNormal =
            ray.Direction - surfaceNormal * ray.Direction.Dot(surfaceNormal);

        // Height dragging currently has no fallback when the camera looks directly along the
        // selected surface normal.
        if (heightPlaneNormal.LengthSquared() <= Mathf.Epsilon * Mathf.Epsilon)
        {
            return;
        }

        placement.HeightPlaneNormal = heightPlaneNormal.Normalized();
        placement.SignedHeight = 0f;
        placement.State = CreationState.SizingHeight;
        Visuals.ClearMeshGhost();
    }

    private void UpdatePreview(Ray ray)
    {
        switch (Visit.Placement.State)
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
        ref Placement placement = ref Visit.Placement;
        if (
            RayGeometry.IntersectRayPlane(ray, placement.BaseAnchor, placement.SurfaceNormal)
            is not { } hit
        )
        {
            return;
        }

        placement.BaseEnd = SnapHorizontalPosition(hit.Position);
        ShowPreview();
    }

    private void UpdateHeight(Ray ray)
    {
        ref Placement placement = ref Visit.Placement;
        if (
            RayGeometry.IntersectRayPlane(ray, placement.BaseEnd, placement.HeightPlaneNormal)
            is not { } hit
        )
        {
            return;
        }

        placement.SignedHeight = SnapDistance(
            (hit.Position - placement.BaseEnd).Dot(placement.SurfaceNormal)
        );
        ShowPreview();
    }

    private void ShowPreview()
    {
        ref readonly Placement placement = ref Visit.Placement;
        if (placement.CanApply)
        {
            using HalfEdgeMesh mesh = placement.CreateMesh(Mathf.Abs(placement.SignedHeight));
            Visuals.CreateMeshGhost(mesh, placement.MeshTransform);
        }
        else if (placement.State == CreationState.SizingBase && placement.HasValidBase)
        {
            using HalfEdgeMesh mesh = placement.CreateMesh(1f);
            Visuals.CreatePlanarWireGhost(
                mesh,
                new Transform3D(Basis.Identity, placement.BaseCenter)
            );
        }
        else
        {
            Visuals.ClearMeshGhost();
        }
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
        return GlobalSettings.GridSnapSize is { } snap ? Mathf.Snapped(distance, snap) : distance;
    }

    private void OnSettingsChanged(PrimitiveToolOptions options)
    {
        _options = options;
        Visit.Placement.Options = options;
        ShowPreview();
    }

    private struct Placement
    {
        public PrimitiveToolOptions Options;
        public CreationState State;
        public Vector3 BaseAnchor;
        public Vector3 BaseEnd;
        public Vector3 SurfaceNormal;
        public Vector3 HeightPlaneNormal;
        public float SignedHeight;

        private readonly Vector2 BaseOffset =>
            new(BaseEnd.X - BaseAnchor.X, BaseEnd.Z - BaseAnchor.Z);
        public readonly Vector3 BaseCenter =>
            Options.Primitive == PrimitiveKind.Box ? (BaseAnchor + BaseEnd) / 2f : BaseAnchor;

        public readonly bool HasValidBase =>
            Options.Primitive switch
            {
                PrimitiveKind.Box => Mathf.Abs(BaseOffset.X) >= MinimumDimension
                    && Mathf.Abs(BaseOffset.Y) >= MinimumDimension,
                PrimitiveKind.Cylinder => BaseOffset.Length() >= MinimumDimension,
                _ => throw new UnreachableException(),
            };

        public readonly bool CanApply =>
            State == CreationState.SizingHeight
            && Mathf.Abs(SignedHeight) >= MinimumDimension
            && HasValidBase;

        public readonly Transform3D MeshTransform =>
            new(Basis.Identity, BaseCenter + Vector3.Up * (SignedHeight / 2f));

        public readonly HalfEdgeMesh CreateMesh(float height) =>
            Options.Primitive switch
            {
                PrimitiveKind.Box => PrimitiveMeshFactory.CreateBox(
                    new BoxDescription(
                        new Vector3(Mathf.Abs(BaseOffset.X), height, Mathf.Abs(BaseOffset.Y))
                    )
                ),
                PrimitiveKind.Cylinder => PrimitiveMeshFactory.CreateCylinder(
                    new CylinderDescription(
                        BaseOffset.Length(),
                        height,
                        Options.Cylinder.RadialSegments
                    )
                ),
                _ => throw new UnreachableException(),
            };
    }

    private sealed class PrimitivePreviewSession(PrimitiveToolOptions options)
        : InteractivePreviewSession
    {
        public Placement Placement = new() { Options = options };
        public Guid AppliedMeshId { get; set; }

        internal override void MoveToHistoryStart() =>
            Placement = new Placement { Options = Placement.Options };
    }

    private sealed class CreatePrimitiveCommand(
        Document document,
        ToolController tools,
        PrimitiveTool tool,
        PrimitivePreviewSession visit
    ) : ApplyInteractivePreviewCommand(tools, tool, visit)
    {
        private readonly Placement _placement = visit.Placement;
        private readonly AddMeshCommand _addMesh = new(
            document,
            visit.Placement.CreateMesh(Mathf.Abs(visit.Placement.SignedHeight)),
            visit.Placement.MeshTransform
        );

        public override string Name => _addMesh.Name;

        protected override void CommitPreviewGeometry()
        {
            _addMesh.Execute();
            visit.AppliedMeshId = _addMesh.MeshId;
        }

        protected override void RevertAppliedGeometry()
        {
            // Transform listens for mesh removal and expects selected objects to exist.
            RestoreOriginalSelection();
            _addMesh.Undo();
            visit.Placement = _placement;
        }

        protected override void ReplayAppliedGeometry() => CommitPreviewGeometry();
    }
}
