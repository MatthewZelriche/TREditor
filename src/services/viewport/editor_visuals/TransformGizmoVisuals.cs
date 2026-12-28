using System;
using System.Collections.Generic;
using Gizmo3DPlugin;
using Godot;

// Owns one camera-sized transform gizmo per editor viewport.
internal sealed class TransformGizmoVisuals : IDisposable
{
    private readonly ViewportVisualLayers _viewportLayers;
    private readonly Dictionary<AppSubViewport, ViewportGizmo> _gizmos = [];
    private ViewportGizmo? _activeGizmo;
    private bool _shown;
    private TransformMode _mode = TransformMode.Translate;
    private TransformSpace _space = TransformSpace.World;
    private Transform3D _transform = Transform3D.Identity;
    private bool _disposed;

    public event Action<Transform3D, bool>? TransformBegin;
    public event Action<Transform3D>? TransformChanged;
    public event Action<bool>? TransformEnd;
    public event Action? TransformCanceled;

    public TransformGizmoVisuals(ViewportVisualLayers viewportLayers)
    {
        ArgumentNullException.ThrowIfNull(viewportLayers);
        _viewportLayers = viewportLayers;
        _viewportLayers.LayerAdded += AddViewport;
        _viewportLayers.LayerRemoving += RemoveViewport;

        foreach (ViewportVisualLayer layer in _viewportLayers.Layers)
        {
            AddViewport(layer);
        }
    }

    public void Show(Transform3D transform, TransformSpace space)
    {
        _shown = true;
        _transform = transform;
        _space = space;
        foreach (ViewportGizmo gizmo in _gizmos.Values)
        {
            gizmo.Show(_transform, _space);
        }
    }

    public void Hide()
    {
        _shown = false;
        foreach (ViewportGizmo gizmo in _gizmos.Values)
        {
            gizmo.Hide();
        }
    }

    public void SetMode(TransformMode mode)
    {
        _mode = mode;
        foreach (ViewportGizmo gizmo in _gizmos.Values)
        {
            gizmo.SetMode(mode);
        }
    }

    public bool HandleInput(SubViewport viewport, InputEvent @event)
    {
        if (
            viewport is not AppSubViewport appViewport
            || !_gizmos.TryGetValue(appViewport, out ViewportGizmo? gizmo)
        )
        {
            return false;
        }

        return gizmo.HandleInput(@event);
    }

    public void CancelDrag()
    {
        if (_activeGizmo is not { } gizmo)
        {
            return;
        }

        _activeGizmo = null;
        gizmo.EndDrag();
    }

    private void AddViewport(ViewportVisualLayer layer)
    {
        if (_gizmos.ContainsKey(layer.Viewport))
        {
            return;
        }

        ViewportGizmo gizmo = new(layer.Viewport, layer.LayerMask, _mode);
        gizmo.TransformBegan += OnTransformBegin;
        gizmo.TransformChanged += OnTransformChanged;
        gizmo.TransformEnded += OnTransformEnd;
        _gizmos.Add(layer.Viewport, gizmo);

        if (_shown)
        {
            gizmo.Show(_transform, _space);
        }
    }

    private void RemoveViewport(ViewportVisualLayer layer)
    {
        if (!_gizmos.Remove(layer.Viewport, out ViewportGizmo? gizmo))
        {
            return;
        }

        if (ReferenceEquals(_activeGizmo, gizmo))
        {
            _activeGizmo = null;
            TransformCanceled?.Invoke();
        }

        gizmo.TransformBegan -= OnTransformBegin;
        gizmo.TransformChanged -= OnTransformChanged;
        gizmo.TransformEnded -= OnTransformEnd;

        // The pane owns these nodes and will free them after this notification.
        // Calling Free here races the pane's queued destruction.
    }

    private void OnTransformBegin(ViewportGizmo gizmo, bool shiftPressed)
    {
        _activeGizmo = gizmo;
        _transform = gizmo.Pivot.GlobalTransform;
        TransformBegin?.Invoke(_transform, shiftPressed);
    }

    private void OnTransformChanged(ViewportGizmo gizmo)
    {
        if (!ReferenceEquals(_activeGizmo, gizmo))
        {
            return;
        }

        _transform = gizmo.Pivot.GlobalTransform;
        foreach (ViewportGizmo other in _gizmos.Values)
        {
            if (!ReferenceEquals(other, gizmo))
            {
                other.SetPivot(_transform);
            }
        }
        TransformChanged?.Invoke(_transform);
    }

    private void OnTransformEnd(ViewportGizmo gizmo, bool released)
    {
        if (!ReferenceEquals(_activeGizmo, gizmo))
        {
            return;
        }

        _activeGizmo = null;
        TransformEnd?.Invoke(released);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewportLayers.LayerAdded -= AddViewport;
        _viewportLayers.LayerRemoving -= RemoveViewport;
        foreach (ViewportGizmo gizmo in _gizmos.Values)
        {
            gizmo.TransformBegan -= OnTransformBegin;
            gizmo.TransformChanged -= OnTransformChanged;
            gizmo.TransformEnded -= OnTransformEnd;
        }
        _gizmos.Clear();
        _activeGizmo = null;
    }

    private sealed class ViewportGizmo
    {
        public Node3D Pivot { get; }
        public Gizmo3D Gizmo { get; }

        public event Action<ViewportGizmo, bool>? TransformBegan;
        public event Action<ViewportGizmo>? TransformChanged;
        public event Action<ViewportGizmo, bool>? TransformEnded;

        private bool _shown;
        private bool _shiftPressed;
        private bool _releasing;

        public ViewportGizmo(SubViewport viewport, uint layer, TransformMode mode)
        {
            Pivot = new Node3D { Name = "TransformPivot" };
            Gizmo = new Gizmo3D
            {
                Name = "TransformGizmo",
                Layers = layer,
                Mode = ToGizmoMode(mode),
                ShowSelectionBox = false,
            };
            Gizmo.Ready += OnReady;
            Gizmo.TransformBegin += OnTransformBegin;
            Gizmo.TransformChanged += OnTransformChanged;
            Gizmo.TransformEnd += OnTransformEnd;
            viewport.AddChild(Pivot);
            viewport.AddChild(Gizmo);
            Gizmo.SetProcessUnhandledInput(false);
        }

        public void SetMode(TransformMode mode)
        {
            Gizmo.Mode = ToGizmoMode(mode);
        }

        public bool HandleInput(InputEvent @event)
        {
            bool wasEditing = Gizmo.Editing;
            if (@event is InputEventMouse mouse)
            {
                ApplySnapSettings();
                _shiftPressed = mouse.ShiftPressed;
                _releasing =
                    mouse
                        is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false };
                Gizmo._UnhandledInput(@event);
                _releasing = false;
            }
            return wasEditing || Gizmo.Editing;
        }

        public void EndDrag()
        {
            using InputEventMouseButton release = new() { ButtonIndex = MouseButton.Left };
            Gizmo._UnhandledInput(release);
        }

        private void ApplySnapSettings()
        {
            if (GlobalSettings.GridSnapSize is { } gridSize)
            {
                Gizmo.TranslateSnap = gridSize;
            }
            if (GlobalSettings.AngleSnapDegrees is { } angle)
            {
                Gizmo.RotateSnap = angle;
            }

            bool enabled = Gizmo.Mode switch
            {
                Gizmo3D.ToolMode.Move => GlobalSettings.GridSnapSize.HasValue,
                Gizmo3D.ToolMode.Rotate => GlobalSettings.AngleSnapDegrees.HasValue,
                _ => false,
            };
            if (!Gizmo.Visible || enabled == Gizmo.Snapping)
            {
                return;
            }

            // Gizmo3D controls its read-only snap state through Ctrl input and clears it on
            // focus loss. Sync before mouse input so its transform and rotation arc agree.
            // This event goes straight to the gizmo, outside Godot's global input routing.
            using InputEventKey snap = new() { Keycode = Key.Ctrl, Pressed = enabled };
            Gizmo._UnhandledInput(snap);
        }

        public void Show(Transform3D transform, TransformSpace space)
        {
            _shown = true;
            Gizmo.UseLocalSpace = space == TransformSpace.Local;
            SetPivot(transform);
            SelectPivotIfReady();
        }

        public void Hide()
        {
            _shown = false;
            if (Gizmo.IsNodeReady())
            {
                Gizmo.ClearSelection();
            }
        }

        public void SetPivot(Transform3D transform)
        {
            Pivot.GlobalTransform = transform;
        }

        private void OnReady()
        {
            SelectPivotIfReady();
        }

        private void SelectPivotIfReady()
        {
            if (_shown && Gizmo.IsNodeReady() && !Gizmo.IsSelected(Pivot))
            {
                Gizmo.Select(Pivot);
            }
        }

        private void OnTransformBegin(int mode)
        {
            TransformBegan?.Invoke(this, _shiftPressed);
        }

        private void OnTransformChanged(int mode, Vector3 value)
        {
            TransformChanged?.Invoke(this);
        }

        private void OnTransformEnd(int mode)
        {
            TransformEnded?.Invoke(this, _releasing);
        }

        private static Gizmo3D.ToolMode ToGizmoMode(TransformMode mode)
        {
            return mode switch
            {
                TransformMode.Translate => Gizmo3D.ToolMode.Move,
                TransformMode.Rotate => Gizmo3D.ToolMode.Rotate,
                TransformMode.Scale => Gizmo3D.ToolMode.Scale,
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
            };
        }
    }
}
