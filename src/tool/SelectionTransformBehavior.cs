using System;
using System.Collections.Generic;
using Godot;
using TREditor.Mesh;

[Flags]
internal enum SupportedTransformModes
{
    Translate = 1 << 0,
    Rotate = 1 << 1,
    Scale = 1 << 2,
}

internal readonly record struct SelectionPick(
    Guid MeshId,
    ulong? ComponentId,
    Vector3 Position,
    Vector3 Normal,
    float Distance
);

// Base class of common functionality inherited by all selection modes,
// overriding abstract classes to provide mode-specific behavior (Object vs Component)
internal abstract class SelectionTransformBehavior
{
    protected Document Document { get; }
    protected CommandStack Commands { get; }
    protected SelectionState Selection { get; }
    protected PickingService Picking { get; }
    protected EditorVisualService? EditorVisuals { get; }

    public abstract SelectionMode SelectionMode { get; }
    public abstract SupportedTransformModes SupportedModes { get; }
    public abstract bool IsTransforming { get; protected set; }

    protected SelectionTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
    {
        Document = document;
        Commands = commands;
        Selection = selection;
        Picking = picking;
        EditorVisuals = editorVisuals;
    }

    public bool Supports(TransformMode mode)
    {
        SupportedTransformModes required = mode switch
        {
            TransformMode.Translate => SupportedTransformModes.Translate,
            TransformMode.Rotate => SupportedTransformModes.Rotate,
            TransformMode.Scale => SupportedTransformModes.Scale,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        return (SupportedModes & required) == required;
    }

    public void HandleSelectionClick(
        Ray ray,
        ComponentPickQuery? componentPick,
        bool additive
    )
    {
        if (Pick(ray, componentPick) is not { } hit)
        {
            if (!additive && !Selection.IsEmpty)
            {
                Commands.Execute(new SelectionChangedCommand(Selection, SelectionMode));
            }
            return;
        }

        if (additive)
        {
            AddToSelection(hit);
        }
        else if (!IsOnlySelected(hit))
        {
            Commands.Execute(
                new SelectionChangedCommand(
                    Selection,
                    SelectionMode,
                    new[] { CreateSelectionGroup(hit) }
                )
            );
        }
    }

    public bool IsSelected(Guid meshId)
    {
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            if (selected.MeshId == meshId)
            {
                return true;
            }
        }
        return false;
    }

    public abstract bool TryGetPivot(out Vector3 pivot);
    public abstract void RefreshVisuals();

    public virtual void UpdateHover(Ray? ray, ComponentPickQuery? componentPick) { }

    public virtual void ClearHover() { }

    public abstract void BeginTransform(Transform3D pivotTransform);
    public abstract void UpdateTransform(Transform3D pivotTransform);
    public abstract void EndTransform();
    public abstract void CancelTransform();

    protected abstract SelectionPick? Pick(
        Ray ray,
        ComponentPickQuery? componentPick
    );

    private MeshSelectionGroup CreateSelectionGroup(SelectionPick hit)
    {
        return hit.ComponentId is { } componentId
            ? new MeshSelectionGroup(hit.MeshId, new[] { componentId })
            : new MeshSelectionGroup(hit.MeshId);
    }

    private bool IsOnlySelected(SelectionPick hit)
    {
        if (
            Selection.MeshSelections.Length != 1
            || Selection.MeshSelections[0].MeshId != hit.MeshId
        )
        {
            return false;
        }

        return hit.ComponentId is { } componentId
            ? Selection.MeshSelections[0].ComponentIds.Length == 1
                && Selection.MeshSelections[0].ComponentIds[0] == componentId
            : Selection.MeshSelections[0].ComponentIds.Length == 0;
    }

    private void AddToSelection(SelectionPick hit)
    {
        List<MeshSelectionGroup> combined = [];
        bool foundMesh = false;
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            if (selected.MeshId != hit.MeshId)
            {
                combined.Add(selected);
                continue;
            }

            foundMesh = true;
            if (hit.ComponentId is not { } componentId)
            {
                return;
            }

            foreach (ulong selectedId in selected.ComponentIds)
            {
                if (selectedId == componentId)
                {
                    return;
                }
            }

            combined.Add(
                new MeshSelectionGroup(hit.MeshId, [.. selected.ComponentIds, componentId])
            );
        }

        if (!foundMesh)
        {
            combined.Add(CreateSelectionGroup(hit));
        }

        Commands.Execute(new SelectionChangedCommand(Selection, SelectionMode, combined));
    }
}

internal sealed class ObjectTransformBehavior : SelectionTransformBehavior
{
    private readonly Dictionary<Guid, Transform3D> _transformsBeforeDrag = [];
    private Transform3D _pivotBeforeDrag;

    public override SelectionMode SelectionMode => SelectionMode.Object;
    public override SupportedTransformModes SupportedModes =>
        SupportedTransformModes.Translate
        | SupportedTransformModes.Rotate
        | SupportedTransformModes.Scale;
    public override bool IsTransforming { get; protected set; }

    public ObjectTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected override SelectionPick? Pick(
        Ray ray,
        ComponentPickQuery? componentPick
    )
    {
        return Picking.PickObject(ray) is { } hit
            ? new SelectionPick(hit.MeshId, null, hit.Position, hit.Normal, hit.Distance)
            : null;
    }

    public override bool TryGetPivot(out Vector3 pivot)
    {
        Vector3 sum = Vector3.Zero;
        int vertexCount = 0;
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            HalfEdgeMesh mesh = Document.GetMesh(selected.MeshId);
            int meshVertexCount = mesh.VertexCount;
            sum +=
                (Document.GetMeshTransform(selected.MeshId) * mesh.GetVertexCentroid())
                * meshVertexCount;
            vertexCount += meshVertexCount;
        }

        pivot = vertexCount == 0 ? Vector3.Zero : sum / vertexCount;
        return vertexCount > 0;
    }

    public override void RefreshVisuals()
    {
        EditorVisuals?.ClearComponentHighlights();
    }

    public override void BeginTransform(Transform3D pivotTransform)
    {
        _transformsBeforeDrag.Clear();
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            _transformsBeforeDrag.Add(selected.MeshId, Document.GetMeshTransform(selected.MeshId));
        }

        _pivotBeforeDrag = pivotTransform;
        IsTransforming = true;
    }

    public override void UpdateTransform(Transform3D pivotTransform)
    {
        if (!IsTransforming)
        {
            return;
        }

        Transform3D delta = pivotTransform * _pivotBeforeDrag.AffineInverse();
        foreach ((Guid meshId, Transform3D before) in _transformsBeforeDrag)
        {
            Document.SetMeshTransform(meshId, delta * before);
        }
    }

    public override void EndTransform()
    {
        if (!IsTransforming)
        {
            return;
        }

        IsTransforming = false;
        List<MeshTransformChange> changes = [];
        foreach ((Guid meshId, Transform3D before) in _transformsBeforeDrag)
        {
            Transform3D after = Document.GetMeshTransform(meshId);
            if (!before.IsEqualApprox(after))
            {
                changes.Add(new MeshTransformChange(meshId, before, after));
            }
        }

        _transformsBeforeDrag.Clear();
        if (changes.Count > 0)
        {
            Commands.Execute(new TransformMeshCommand(Document, changes));
        }
    }

    public override void CancelTransform()
    {
        if (!IsTransforming)
        {
            return;
        }

        foreach ((Guid meshId, Transform3D transform) in _transformsBeforeDrag)
        {
            Document.SetMeshTransform(meshId, transform);
        }
        _transformsBeforeDrag.Clear();
        IsTransforming = false;
    }
}

internal readonly record struct VertexPositionBefore(VertexID Vertex, Vector3 Position);

internal abstract class ComponentTransformBehavior : SelectionTransformBehavior
{
    private readonly Dictionary<Guid, List<VertexPositionBefore>> _verticesBeforeDrag = [];
    private Transform3D _pivotBeforeDrag;
    private SelectionPick? _hovered;

    public override SupportedTransformModes SupportedModes => SupportedTransformModes.Translate;
    public override bool IsTransforming { get; protected set; }

    protected ComponentTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected virtual bool ShowsHover => false;

    protected bool IsActive(Guid meshId, ulong componentId)
    {
        if (
            _hovered is { } hovered
            && hovered.MeshId == meshId
            && hovered.ComponentId == componentId
        )
        {
            return true;
        }

        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            if (selected.MeshId != meshId)
            {
                continue;
            }

            foreach (ulong selectedId in selected.ComponentIds)
            {
                if (selectedId == componentId)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public override void UpdateHover(Ray? ray, ComponentPickQuery? componentPick)
    {
        SelectionPick? hovered =
            ShowsHover && ray is { } pickingRay
                ? Pick(pickingRay, componentPick)
                : null;
        if (SameComponent(_hovered, hovered))
        {
            return;
        }

        SelectionPick? previous = _hovered;
        _hovered = hovered;
        UpdateHighlight(previous);
        UpdateHighlight(hovered);
    }

    public override void ClearHover()
    {
        if (!_hovered.HasValue)
        {
            return;
        }

        SelectionPick previous = _hovered.Value;
        _hovered = null;
        UpdateHighlight(previous);
    }

    private void UpdateHighlight(SelectionPick? pick)
    {
        if (pick is not { } selected || selected.ComponentId is not { } componentId)
        {
            return;
        }

        EditorVisuals?.SetComponentHighlightActive(
            selected.MeshId,
            componentId,
            IsActive(selected.MeshId, componentId)
        );
    }

    private static bool SameComponent(SelectionPick? first, SelectionPick? second)
    {
        return first?.MeshId == second?.MeshId && first?.ComponentId == second?.ComponentId;
    }

    protected override SelectionPick? Pick(
        Ray ray,
        ComponentPickQuery? componentPick
    )
    {
        ComponentHitResult? result = SelectionMode == SelectionMode.Face
            ? Picking.PickFace(ray)
            : componentPick is { } query
                ? Picking.PickComponent(query, SelectionMode)
                : null;
        return result is { } hit
            ? new SelectionPick(hit.MeshId, hit.ComponentId, hit.Position, hit.Normal, hit.Distance)
            : null;
    }

    public override bool TryGetPivot(out Vector3 pivot)
    {
        Dictionary<Guid, HashSet<VertexID>> vertices = ResolveSelectedVertices();
        Vector3 sum = Vector3.Zero;
        int count = 0;
        foreach ((Guid meshId, HashSet<VertexID> meshVertices) in vertices)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            Transform3D transform = Document.GetMeshTransform(meshId);
            foreach (VertexID vertex in meshVertices)
            {
                sum += transform * mesh.GetVertexPosition(vertex);
                count++;
            }
        }

        pivot = count == 0 ? Vector3.Zero : sum / count;
        return count > 0;
    }

    public override void BeginTransform(Transform3D pivotTransform)
    {
        _verticesBeforeDrag.Clear();
        foreach ((Guid meshId, HashSet<VertexID> vertices) in ResolveSelectedVertices())
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            List<VertexPositionBefore> positions = [];
            foreach (VertexID vertex in vertices)
            {
                positions.Add(new VertexPositionBefore(vertex, mesh.GetVertexPosition(vertex)));
            }
            _verticesBeforeDrag.Add(meshId, positions);
        }

        _pivotBeforeDrag = pivotTransform;
        IsTransforming = true;
    }

    public override void UpdateTransform(Transform3D pivotTransform)
    {
        if (!IsTransforming)
        {
            return;
        }

        Vector3 translation = pivotTransform.Origin - _pivotBeforeDrag.Origin;
        foreach ((Guid meshId, List<VertexPositionBefore> positions) in _verticesBeforeDrag)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            Transform3D meshTransform = Document.GetMeshTransform(meshId);
            Transform3D inverse = meshTransform.AffineInverse();
            foreach (VertexPositionBefore vertex in positions)
            {
                Vector3 worldPosition = meshTransform * vertex.Position + translation;
                mesh.SetVertexPosition(vertex.Vertex, inverse * worldPosition);
            }
            Document.MarkMeshGeometryDirty(meshId);
        }
    }

    public override void EndTransform()
    {
        if (!IsTransforming)
        {
            return;
        }

        IsTransforming = false;
        List<ComponentVertexChange> changes = [];
        foreach ((Guid meshId, List<VertexPositionBefore> positions) in _verticesBeforeDrag)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            foreach (VertexPositionBefore vertex in positions)
            {
                Vector3 after = mesh.GetVertexPosition(vertex.Vertex);
                if (!vertex.Position.IsEqualApprox(after))
                {
                    changes.Add(
                        new ComponentVertexChange(meshId, vertex.Vertex, vertex.Position, after)
                    );
                }
            }
        }

        _verticesBeforeDrag.Clear();
        if (changes.Count > 0)
        {
            Commands.Execute(new TransformComponentsCommand(Document, changes));
        }
    }

    public override void CancelTransform()
    {
        if (!IsTransforming)
        {
            return;
        }

        foreach ((Guid meshId, List<VertexPositionBefore> positions) in _verticesBeforeDrag)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            foreach (VertexPositionBefore vertex in positions)
            {
                mesh.SetVertexPosition(vertex.Vertex, vertex.Position);
            }
            Document.MarkMeshGeometryDirty(meshId);
        }
        _verticesBeforeDrag.Clear();
        IsTransforming = false;
    }

    protected Dictionary<Guid, HashSet<VertexID>> ResolveSelectedVertices()
    {
        Dictionary<Guid, HashSet<VertexID>> result = [];
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            HalfEdgeMesh mesh = Document.GetMesh(selected.MeshId);
            HashSet<VertexID> vertices = [];
            foreach (ulong componentId in selected.ComponentIds)
            {
                CollectVertices(mesh, componentId, vertices);
            }
            result.Add(selected.MeshId, vertices);
        }
        return result;
    }

    protected abstract void CollectVertices(
        HalfEdgeMesh mesh,
        ulong componentId,
        HashSet<VertexID> vertices
    );
}

internal sealed class VertexTransformBehavior : ComponentTransformBehavior
{
    public override SelectionMode SelectionMode => SelectionMode.Vertex;
    protected override bool ShowsHover => true;

    public VertexTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected override void CollectVertices(
        HalfEdgeMesh mesh,
        ulong componentId,
        HashSet<VertexID> vertices
    )
    {
        vertices.Add(new VertexID(componentId));
    }

    public override void RefreshVisuals()
    {
        if (EditorVisuals is null)
        {
            return;
        }

        List<VertexHighlightVisual> highlights = [];
        foreach ((Guid meshId, DocumentMesh documentMesh) in Document.GetMeshes())
        {
            HashSet<VertexID> vertices = [];
            foreach (MeshEdge edge in documentMesh.Mesh.Edges())
            {
                (VertexID first, VertexID second) = documentMesh.Mesh.GetVertices(edge);
                vertices.Add(first);
                vertices.Add(second);
            }

            foreach (VertexID vertex in vertices)
            {
                highlights.Add(
                    new VertexHighlightVisual(
                        meshId,
                        vertex.Value,
                        documentMesh.Transform * documentMesh.Mesh.GetVertexPosition(vertex),
                        IsActive(meshId, vertex.Value)
                    )
                );
            }
        }
        EditorVisuals.ShowVertexHighlights(highlights);
    }
}

internal sealed class EdgeTransformBehavior : ComponentTransformBehavior
{
    public override SelectionMode SelectionMode => SelectionMode.Edge;
    protected override bool ShowsHover => true;

    public EdgeTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected override void CollectVertices(
        HalfEdgeMesh mesh,
        ulong componentId,
        HashSet<VertexID> vertices
    )
    {
        MeshEdge edge = mesh.GetEdge(new HalfEdgeID(componentId));
        (VertexID first, VertexID second) = mesh.GetVertices(edge);
        vertices.Add(first);
        vertices.Add(second);
    }

    public override void RefreshVisuals()
    {
        if (EditorVisuals is null)
        {
            return;
        }

        List<EdgeHighlightVisual> highlights = [];
        foreach ((Guid meshId, DocumentMesh documentMesh) in Document.GetMeshes())
        {
            foreach (MeshEdge edge in documentMesh.Mesh.Edges())
            {
                (VertexID first, VertexID second) = documentMesh.Mesh.GetVertices(edge);
                highlights.Add(
                    new EdgeHighlightVisual(
                        meshId,
                        edge.Id,
                        documentMesh.Transform * documentMesh.Mesh.GetVertexPosition(first),
                        documentMesh.Transform * documentMesh.Mesh.GetVertexPosition(second),
                        IsActive(meshId, edge.Id)
                    )
                );
            }
        }
        EditorVisuals.ShowEdgeHighlights(highlights);
    }
}

internal sealed class FaceTransformBehavior : ComponentTransformBehavior
{
    public override SelectionMode SelectionMode => SelectionMode.Face;

    public FaceTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected override void CollectVertices(
        HalfEdgeMesh mesh,
        ulong componentId,
        HashSet<VertexID> vertices
    )
    {
        foreach (HalfEdgeID halfEdge in mesh.HalfEdges(new FaceID(componentId)))
        {
            vertices.Add(mesh.GetOrigin(halfEdge));
        }
    }

    public override void RefreshVisuals()
    {
        if (EditorVisuals is null)
        {
            return;
        }

        List<FaceHighlightVisual> highlights = [];
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            HalfEdgeMesh mesh = Document.GetMesh(selected.MeshId);
            Transform3D transform = Document.GetMeshTransform(selected.MeshId);
            foreach (ulong componentId in selected.ComponentIds)
            {
                highlights.Add(new FaceHighlightVisual(mesh, new FaceID(componentId), transform));
            }
        }
        EditorVisuals.ShowFaceHighlights(highlights);
    }
}
