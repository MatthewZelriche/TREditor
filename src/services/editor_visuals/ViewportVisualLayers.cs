using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using BitOperations = System.Numerics.BitOperations;

// Assigns one visual layer to each editor viewport and configures its camera so
// viewport-specific effects are not rendered by the other editor cameras.
internal sealed class ViewportVisualLayers : IDisposable
{
    private const int FirstViewportLayer = 1;
    private const int LastViewportLayer = 19;

    private readonly MainViewportArea _viewportArea;
    private readonly Dictionary<AppSubViewport, ViewportVisualLayer> _layers = [];
    private readonly HashSet<int> _usedLayerIndices = [];
    private bool _disposed;

    public event Action<ViewportVisualLayer>? LayerAdded;
    public event Action<ViewportVisualLayer>? LayerRemoving;

    public IEnumerable<ViewportVisualLayer> Layers => _layers.Values;

    public ViewportVisualLayers(MainViewportArea viewportArea)
    {
        ArgumentNullException.ThrowIfNull(viewportArea);
        _viewportArea = viewportArea;
        _viewportArea.ViewportAdded += AddViewport;
        _viewportArea.ViewportRemoved += RemoveViewport;

        foreach (AppSubViewport viewport in _viewportArea.Viewports)
        {
            AddViewport(viewport);
        }
    }

    public bool TryGetLayer(AppSubViewport viewport, out ViewportVisualLayer? layer)
    {
        return _layers.TryGetValue(viewport, out layer);
    }

    private void AddViewport(AppSubViewport viewport)
    {
        if (_layers.ContainsKey(viewport))
        {
            return;
        }

        int layerIndex = FindAvailableLayerIndex();
        Debug.Assert(layerIndex >= FirstViewportLayer);
        if (layerIndex < FirstViewportLayer)
        {
            return;
        }

        uint layerMask = 1u << layerIndex;
        foreach (ViewportVisualLayer existing in _layers.Values)
        {
            existing.Camera.CullMask &= ~layerMask;
        }

        Camera3D camera = viewport.GetNode<Camera3D>("Camera3D");
        uint originalCullMask = camera.CullMask;
        uint assignedLayerMask = layerMask;
        foreach (ViewportVisualLayer existing in _layers.Values)
        {
            assignedLayerMask |= existing.LayerMask;
        }
        camera.CullMask = (camera.CullMask & ~assignedLayerMask) | layerMask;

        ViewportVisualLayer layer = new(
            viewport,
            camera,
            originalCullMask,
            layerMask,
            layerIndex
        );
        _layers.Add(viewport, layer);
        _usedLayerIndices.Add(layerIndex);
        LayerAdded?.Invoke(layer);
    }

    private void RemoveViewport(AppSubViewport viewport)
    {
        if (!_layers.Remove(viewport, out ViewportVisualLayer? layer))
        {
            return;
        }

        LayerRemoving?.Invoke(layer);
        _usedLayerIndices.Remove(layer.LayerIndex);
        RestoreCameraMask(layer);
    }

    private int FindAvailableLayerIndex()
    {
        for (int layer = LastViewportLayer; layer >= FirstViewportLayer; layer--)
        {
            if (!_usedLayerIndices.Contains(layer))
            {
                return layer;
            }
        }

        return -1;
    }

    private static void RestoreCameraMask(ViewportVisualLayer layer)
    {
        if (GodotObject.IsInstanceValid(layer.Camera))
        {
            layer.Camera.CullMask = layer.OriginalCullMask;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewportArea.ViewportAdded -= AddViewport;
        _viewportArea.ViewportRemoved -= RemoveViewport;
        foreach (ViewportVisualLayer layer in _layers.Values)
        {
            LayerRemoving?.Invoke(layer);
            RestoreCameraMask(layer);
        }
        _layers.Clear();
        _usedLayerIndices.Clear();
    }
}

internal sealed class ViewportVisualLayer
{
    public AppSubViewport Viewport { get; }
    public Camera3D Camera { get; }
    public uint OriginalCullMask { get; }
    public uint LayerMask { get; }
    public int LayerIndex { get; }

    public ViewportVisualLayer(
        AppSubViewport viewport,
        Camera3D camera,
        uint originalCullMask,
        uint layerMask,
        int layerIndex
    )
    {
        Viewport = viewport;
        Camera = camera;
        OriginalCullMask = originalCullMask;
        LayerMask = layerMask;
        LayerIndex = layerIndex;
        Debug.Assert(BitOperations.PopCount(layerMask) == 1);
        Debug.Assert(BitOperations.TrailingZeroCount(layerMask) == layerIndex);
    }
}
