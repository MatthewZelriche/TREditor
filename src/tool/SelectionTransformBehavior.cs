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
    public virtual bool IsShiftDrag => false;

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

    public void HandleSelectionInput(ViewportInputEvent input)
    {
        if (input.InputEvent is InputEventMouseMotion)
        {
            UpdateHover(input.Ray, input.ComponentPick);
        }
        else if (
            input.Ray is { } ray
            && input.InputEvent
                is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } button
        )
        {
            HandleSelectionClick(ray, input.ComponentPick, button.ShiftPressed);
        }
    }

    private void HandleSelectionClick(Ray ray, ComponentPickQuery? componentPick, bool additive)
    {
        if (Pick(ray, componentPick) is not { } hit)
        {
            if (!additive && !Selection.IsEmpty)
            {
                Commands.Execute(new SelectionChangedCommand(Selection, []));
            }
            return;
        }

        if (additive)
        {
            AddToSelection(hit);
        }
        else if (!IsOnlySelected(hit))
        {
            Commands.Execute(new SelectionChangedCommand(Selection, [CreateSelectionGroup(hit)]));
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

    public abstract bool TryGetPivot(TransformSpace space, out Transform3D pivot);

    public abstract void RefreshVisuals();

    public virtual void UpdateHover(Ray? ray, ComponentPickQuery? componentPick) { }

    public virtual void ClearHover() { }

    public abstract void BeginTransform(Transform3D pivotTransform, TransformSpace space);
    public abstract void UpdateTransform(Transform3D pivotTransform);
    public abstract void EndTransform();
    public abstract void CancelTransform();

    protected abstract SelectionPick? Pick(Ray ray, ComponentPickQuery? componentPick);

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

        Commands.Execute(new SelectionChangedCommand(Selection, combined));
    }
}

internal sealed class ObjectTransformBehavior : SelectionTransformBehavior
{
    private readonly Dictionary<Guid, Transform3D> _transformsBeforeDrag = [];
    private readonly Dictionary<Guid, MeshDuplication> _duplicates = [];
    private Transform3D _pivotBeforeDrag;
    private DocumentSceneSynchronizer? _duplicateScene;

    public override SelectionMode SelectionMode => SelectionMode.Object;
    public override SupportedTransformModes SupportedModes =>
        SupportedTransformModes.Translate
        | SupportedTransformModes.Rotate
        | SupportedTransformModes.Scale;
    public override bool IsTransforming { get; protected set; }
    public override bool IsShiftDrag => _duplicateScene is not null;

    public ObjectTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    protected override SelectionPick? Pick(Ray ray, ComponentPickQuery? componentPick)
    {
        return Picking.PickObject(ray) is { } hit
            ? new SelectionPick(hit.MeshId, null, hit.Position, hit.Normal, hit.Distance)
            : null;
    }

    public override bool TryGetPivot(TransformSpace space, out Transform3D pivot)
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

        pivot = vertexCount == 0 ? default : new Transform3D(Basis.Identity, sum / vertexCount);
        return vertexCount > 0;
    }

    public override void RefreshVisuals()
    {
        EditorVisuals?.ClearComponentHighlights();
    }

    public override void BeginTransform(Transform3D pivotTransform, TransformSpace space)
    {
        _transformsBeforeDrag.Clear();
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            _transformsBeforeDrag.Add(selected.MeshId, Document.GetMeshTransform(selected.MeshId));
        }

        _pivotBeforeDrag = pivotTransform;
        IsTransforming = true;
    }

    public void BeginDuplicate(Transform3D pivotTransform, DocumentSceneSynchronizer scene)
    {
        BeginTransform(pivotTransform, TransformSpace.World);
        _duplicateScene = scene;
    }

    public override void UpdateTransform(Transform3D pivotTransform)
    {
        if (!IsTransforming)
        {
            return;
        }

        Transform3D delta = pivotTransform * _pivotBeforeDrag.AffineInverse();
        if (_duplicateScene is { } scene)
        {
            UpdateDuplicatePreviews(scene, delta);
            return;
        }

        foreach ((Guid meshId, Transform3D before) in _transformsBeforeDrag)
        {
            Document.SetMeshTransform(meshId, delta * before);
        }
    }

    private void UpdateDuplicatePreviews(DocumentSceneSynchronizer scene, Transform3D delta)
    {
        if (delta.IsEqualApprox(Transform3D.Identity))
        {
            ClearDuplicatePreviews(scene);
            return;
        }

        foreach ((Guid sourceId, Transform3D before) in _transformsBeforeDrag)
        {
            Guid copyId = _duplicates.TryGetValue(sourceId, out MeshDuplication copy)
                ? copy.MeshId
                : Guid.NewGuid();
            Transform3D transform = delta * before;
            scene.ShowMeshCopyPreview(copyId, sourceId, transform);
            _duplicates[sourceId] = new MeshDuplication(sourceId, copyId, transform);
        }
    }

    public override void EndTransform()
    {
        if (!IsTransforming)
        {
            return;
        }

        IsTransforming = false;
        if (_duplicateScene is { } scene)
        {
            DuplicateMeshCommand? command =
                _duplicates.Count == 0
                    ? null
                    : new DuplicateMeshCommand(Document, Selection, _duplicates.Values);
            ClearDuplicatePreviews(scene);
            _duplicateScene = null;
            _transformsBeforeDrag.Clear();
            if (command is not null)
            {
                Commands.Execute(command);
            }
            return;
        }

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

        if (_duplicateScene is { } scene)
        {
            ClearDuplicatePreviews(scene);
            _duplicateScene = null;
        }
        else
        {
            foreach ((Guid meshId, Transform3D transform) in _transformsBeforeDrag)
            {
                Document.SetMeshTransform(meshId, transform);
            }
        }
        _transformsBeforeDrag.Clear();
        IsTransforming = false;
    }

    private void ClearDuplicatePreviews(DocumentSceneSynchronizer scene)
    {
        foreach (MeshDuplication copy in _duplicates.Values)
        {
            scene.ClearMeshCopyPreview(copy.MeshId);
        }
        _duplicates.Clear();
    }
}

internal readonly record struct VertexPositionBefore(VertexID Vertex, Vector3 Position);

internal sealed class ComponentTranslation(
    Transform3D startPivot,
    IReadOnlyDictionary<Guid, List<VertexPositionBefore>> vertices,
    Dictionary<(Guid MeshId, VertexID Vertex), (Basis Sum, int Count)>? vertexBases
)
{
    public readonly record struct MeshTranslation(
        Basis WorldToMesh,
        Vector3 MeshOffset,
        Vector3 GizmoOffset
    );

    public IReadOnlyDictionary<Guid, List<VertexPositionBefore>> Vertices { get; } = vertices;

    public Vector3 GetWorldOffset(Transform3D pivot) => pivot.Origin - startPivot.Origin;

    public MeshTranslation GetMeshTranslation(Transform3D meshTransform, Transform3D pivot)
    {
        Vector3 worldOffset = GetWorldOffset(pivot);
        Basis worldToMesh = meshTransform.Basis.Inverse();
        Vector3 gizmoOffset = vertexBases is null
            ? Vector3.Zero
            : startPivot.Basis.Transposed() * worldOffset;
        return new MeshTranslation(worldToMesh, worldToMesh * worldOffset, gizmoOffset);
    }

    public Vector3 GetTranslatedPosition(
        Guid meshId,
        VertexPositionBefore vertex,
        MeshTranslation translation
    )
    {
        Vector3 offset = translation.MeshOffset;
        if (vertexBases?.TryGetValue((meshId, vertex.Vertex), out var basis) == true)
        {
            offset = translation.WorldToMesh * (basis.Sum * translation.GizmoOffset / basis.Count);
        }
        return vertex.Position + offset;
    }
}

internal abstract class ComponentTransformBehavior : SelectionTransformBehavior
{
    private ComponentTranslation? _translation;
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

    protected bool IsActive(Guid meshId, ulong componentId)
    {
        return (
                _hovered is { } hovered
                && hovered.MeshId == meshId
                && hovered.ComponentId == componentId
            ) || IsComponentSelected(meshId, componentId);
    }

    protected bool IsComponentSelected(Guid meshId, ulong componentId)
    {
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
        SelectionPick? hovered = ray is { } pickingRay ? Pick(pickingRay, componentPick) : null;
        if (SameComponent(_hovered, hovered))
        {
            return;
        }

        SelectionPick? previous = _hovered;
        _hovered = hovered;
        OnHoverChanged(previous, hovered);
    }

    public override void ClearHover()
    {
        if (!_hovered.HasValue)
        {
            return;
        }

        SelectionPick previous = _hovered.Value;
        _hovered = null;
        OnHoverChanged(previous, null);
    }

    protected virtual void OnHoverChanged(SelectionPick? previous, SelectionPick? hovered)
    {
        UpdateHighlight(previous);
        UpdateHighlight(hovered);
    }

    private void UpdateHighlight(SelectionPick? pick)
    {
        if (pick is not { } selected || selected.ComponentId is not { } componentId)
        {
            return;
        }

        EditorVisuals?.SetComponentHighlightActive(
            SelectionMode,
            selected.MeshId,
            componentId,
            IsActive(selected.MeshId, componentId)
        );
    }

    private static bool SameComponent(SelectionPick? first, SelectionPick? second)
    {
        return first?.MeshId == second?.MeshId && first?.ComponentId == second?.ComponentId;
    }

    protected override SelectionPick? Pick(Ray ray, ComponentPickQuery? componentPick)
    {
        ComponentHitResult? result =
            SelectionMode == SelectionMode.Face ? Picking.PickFace(ray)
            : componentPick is { } query ? Picking.PickComponent(query, SelectionMode)
            : null;
        return result is { } hit
            ? new SelectionPick(hit.MeshId, hit.ComponentId, hit.Position, hit.Normal, hit.Distance)
            : null;
    }

    public override bool TryGetPivot(TransformSpace space, out Transform3D pivot)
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

        pivot = count == 0 ? default : new Transform3D(Basis.Identity, sum / count);
        return count > 0;
    }

    public override void BeginTransform(Transform3D pivotTransform, TransformSpace space)
    {
        _translation = CaptureTranslation(pivotTransform, space);
        IsTransforming = true;
    }

    public ComponentTranslation CaptureTranslation(Transform3D pivotTransform, TransformSpace space)
    {
        Dictionary<Guid, List<VertexPositionBefore>> verticesBeforeDrag = [];
        foreach ((Guid meshId, HashSet<VertexID> vertices) in ResolveSelectedVertices())
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            List<VertexPositionBefore> positions = [];
            foreach (VertexID vertex in vertices)
            {
                positions.Add(new VertexPositionBefore(vertex, mesh.GetVertexPosition(vertex)));
            }
            verticesBeforeDrag.Add(meshId, positions);
        }

        return new ComponentTranslation(
            pivotTransform,
            verticesBeforeDrag,
            space == TransformSpace.Local && Selection.Count > 1 ? GetGroupTranslationBases() : null
        );
    }

    protected abstract Dictionary<
        (Guid MeshId, VertexID Vertex),
        (Basis Sum, int Count)
    >? GetGroupTranslationBases();

    public override void UpdateTransform(Transform3D pivotTransform)
    {
        if (_translation is not { } translation)
        {
            return;
        }

        foreach ((Guid meshId, List<VertexPositionBefore> positions) in translation.Vertices)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            ComponentTranslation.MeshTranslation meshTranslation = translation.GetMeshTranslation(
                Document.GetMeshTransform(meshId),
                pivotTransform
            );
            foreach (VertexPositionBefore vertex in positions)
            {
                mesh.SetVertexPositionPreview(
                    vertex.Vertex,
                    translation.GetTranslatedPosition(meshId, vertex, meshTranslation)
                );
            }
            Document.MarkMeshGeometryDirty(meshId);
        }
    }

    public override void EndTransform()
    {
        if (_translation is not { } translation)
        {
            return;
        }

        _translation = null;
        IsTransforming = false;
        List<ComponentVertexChange> changes = [];
        foreach ((Guid meshId, List<VertexPositionBefore> positions) in translation.Vertices)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            int changeCountBefore = changes.Count;
            foreach (VertexPositionBefore vertex in positions)
            {
                Vector3 after = mesh.GetVertexPosition(vertex.Vertex);
                mesh.SetVertexPositionPreview(vertex.Vertex, vertex.Position);
                if (!vertex.Position.IsEqualApprox(after))
                {
                    changes.Add(new ComponentVertexChange(meshId, vertex.Vertex, after));
                }
            }
            if (changes.Count == changeCountBefore)
            {
                Document.MarkMeshGeometryDirty(meshId);
            }
        }

        if (changes.Count > 0)
        {
            Commands.Execute(new TransformComponentsCommand(Document, changes));
        }
    }

    public override void CancelTransform()
    {
        if (_translation is not { } translation)
        {
            return;
        }

        foreach ((Guid meshId, List<VertexPositionBefore> positions) in translation.Vertices)
        {
            HalfEdgeMesh mesh = Document.GetMesh(meshId);
            foreach (VertexPositionBefore vertex in positions)
            {
                mesh.SetVertexPositionPreview(vertex.Vertex, vertex.Position);
            }
            Document.MarkMeshGeometryDirty(meshId);
        }
        _translation = null;
        IsTransforming = false;
    }

    private Dictionary<Guid, HashSet<VertexID>> ResolveSelectedVertices()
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

    protected static void AddVertexTranslationBasis(
        Dictionary<(Guid MeshId, VertexID Vertex), (Basis Sum, int Count)> bases,
        Guid meshId,
        VertexID vertex,
        Basis basis
    )
    {
        var key = (meshId, vertex);
        (Basis sum, int count) = bases.GetValueOrDefault(key);
        bases[key] = (new Basis(sum.X + basis.X, sum.Y + basis.Y, sum.Z + basis.Z), count + 1);
    }

    protected static Vector3 GetWorldFaceNormal(
        HalfEdgeMesh mesh,
        FaceID face,
        Basis normalTransform
    )
    {
        return face.IsValid
            ? (normalTransform * mesh.GetFaceAreaNormal(face)).Normalized()
            : Vector3.Zero;
    }
}

internal abstract class EdgeAlignedTransformBehavior : ComponentTransformBehavior
{
    protected EdgeAlignedTransformBehavior(
        Document document,
        CommandStack commands,
        SelectionState selection,
        PickingService picking,
        EditorVisualService? editorVisuals
    )
        : base(document, commands, selection, picking, editorVisuals) { }

    public sealed override bool TryGetPivot(TransformSpace space, out Transform3D pivot)
    {
        if (space == TransformSpace.World)
        {
            return base.TryGetPivot(space, out pivot);
        }

        if (Selection.MeshSelections.IsEmpty)
        {
            pivot = default;
            return false;
        }

        MeshSelectionGroup first = Selection.MeshSelections[0];
        pivot = GetComponentPivot(Document.GetDocumentMesh(first.MeshId), first.ComponentIds[0]);
        return true;
    }

    protected sealed override Dictionary<
        (Guid MeshId, VertexID Vertex),
        (Basis Sum, int Count)
    > GetGroupTranslationBases()
    {
        Dictionary<(Guid MeshId, VertexID Vertex), (Basis Sum, int Count)> bases = [];
        HashSet<VertexID> vertices = [];
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            DocumentMesh mesh = Document.GetDocumentMesh(selected.MeshId);
            foreach (ulong componentId in selected.ComponentIds)
            {
                Basis basis = GetComponentPivot(mesh, componentId).Basis;
                vertices.Clear();
                CollectVertices(mesh.Mesh, componentId, vertices);
                foreach (VertexID vertex in vertices)
                {
                    AddVertexTranslationBasis(bases, selected.MeshId, vertex, basis);
                }
            }
        }

        return bases;
    }

    protected abstract Transform3D GetComponentPivot(DocumentMesh mesh, ulong componentId);

    protected static Basis CreateBasis(Vector3 tangent, Vector3 referenceDirection)
    {
        if (tangent.IsZeroApprox())
        {
            return Basis.Identity;
        }

        Vector3 zAxis = referenceDirection - tangent * tangent.Dot(referenceDirection);
        if (zAxis.IsZeroApprox())
        {
            Vector3 reference = Mathf.Abs(tangent.Y) < 0.99f ? Vector3.Up : Vector3.Back;
            zAxis = reference - tangent * tangent.Dot(reference);
        }

        zAxis = zAxis.Normalized();
        return new Basis(tangent.Cross(zAxis), tangent, zAxis);
    }
}

internal sealed class VertexTransformBehavior : EdgeAlignedTransformBehavior
{
    public override SelectionMode SelectionMode => SelectionMode.Vertex;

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

    protected override Transform3D GetComponentPivot(DocumentMesh documentMesh, ulong componentId)
    {
        HalfEdgeMesh mesh = documentMesh.Mesh;
        Transform3D transform = documentMesh.Transform;
        VertexID vertex = new(componentId);
        Vector3 position = mesh.GetVertexPosition(vertex);
        Vector3 tangent = Vector3.Zero;
        HalfEdgeID primaryEdge = default;
        float bestLengthSquared = 0f;
        bool bestIsAngled = false;
        foreach (HalfEdgeID halfEdge in mesh.HalfEdges(vertex))
        {
            Vector3 edge = GetOutgoingVector(mesh, halfEdge, position, transform.Basis);
            float lengthSquared = edge.LengthSquared();
            if (lengthSquared == 0f)
            {
                continue;
            }

            Vector3 direction = edge / Mathf.Sqrt(lengthSquared);
            int dominantAxis = (int)direction.Abs().MaxAxisIndex();
            bool angled = !Mathf.IsEqualApprox(Mathf.Abs(direction[dominantAxis]), 1f);
            bool preferredLength =
                lengthSquared > bestLengthSquared
                || (lengthSquared == bestLengthSquared && halfEdge.CompareTo(primaryEdge) < 0);
            if ((angled && !bestIsAngled) || (angled == bestIsAngled && preferredLength))
            {
                tangent = direction;
                primaryEdge = halfEdge;
                bestLengthSquared = lengthSquared;
                bestIsAngled = angled;
            }
        }

        Vector3 referenceDirection = Vector3.Zero;
        float bestAlignment = float.PositiveInfinity;
        HalfEdgeID secondaryEdge = default;
        foreach (HalfEdgeID halfEdge in mesh.HalfEdges(vertex))
        {
            if (halfEdge == primaryEdge)
            {
                continue;
            }

            Vector3 direction = GetOutgoingVector(mesh, halfEdge, position, transform.Basis)
                .Normalized();
            if (direction.IsZeroApprox())
            {
                continue;
            }

            // The edge closest to perpendicular gives the most stable projected direction.
            float alignment = Mathf.Abs(tangent.Dot(direction));
            bool preferred = Mathf.IsEqualApprox(alignment, bestAlignment)
                ? halfEdge.CompareTo(secondaryEdge) < 0
                : alignment < bestAlignment;
            if (preferred)
            {
                referenceDirection = direction;
                bestAlignment = alignment;
                secondaryEdge = halfEdge;
            }
        }

        return new Transform3D(CreateBasis(tangent, referenceDirection), transform * position);
    }

    private static Vector3 GetOutgoingVector(
        HalfEdgeMesh mesh,
        HalfEdgeID halfEdge,
        Vector3 origin,
        Basis meshBasis
    ) => meshBasis * (mesh.GetVertexPosition(mesh.GetDestination(halfEdge)) - origin);

    public override void RefreshVisuals() => EditorVisuals?.ShowMeshVertices(Document, IsActive);
}

internal sealed class EdgeTransformBehavior : EdgeAlignedTransformBehavior
{
    public override SelectionMode SelectionMode => SelectionMode.Edge;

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

    protected override Transform3D GetComponentPivot(DocumentMesh documentMesh, ulong componentId)
    {
        HalfEdgeMesh mesh = documentMesh.Mesh;
        Transform3D transform = documentMesh.Transform;
        MeshEdge edge = mesh.GetEdge(new HalfEdgeID(componentId));
        (VertexID first, VertexID second) = mesh.GetVertices(edge);
        Vector3 start = mesh.GetVertexPosition(first);
        Vector3 end = mesh.GetVertexPosition(second);
        Vector3 tangent = (transform.Basis * (end - start)).Normalized();
        int dominantAxis = (int)tangent.Abs().MaxAxisIndex();
        if (tangent[dominantAxis] < 0f)
        {
            tangent = -tangent;
        }

        Vector3 anchorNormal = GetAnchorNormal(mesh, edge, transform.Basis);
        return new Transform3D(
            CreateBasis(tangent, anchorNormal),
            transform * ((start + end) * 0.5f)
        );
    }

    private static Vector3 GetAnchorNormal(HalfEdgeMesh mesh, MeshEdge edge, Basis meshBasis)
    {
        if (meshBasis.Determinant() == 0f)
        {
            return Vector3.Zero;
        }

        // The canonical half-edge order makes the anchor independent of the pick direction.
        Basis normalTransform = meshBasis.Inverse().Transposed();
        Vector3 firstNormal = GetWorldFaceNormal(mesh, mesh.GetFace(edge.First), normalTransform);
        return firstNormal.IsZeroApprox()
            ? GetWorldFaceNormal(mesh, mesh.GetFace(edge.Second), normalTransform)
            : firstNormal;
    }

    public override void RefreshVisuals() => EditorVisuals?.ShowEdgeHighlights(IsActive);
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

    protected override void OnHoverChanged(SelectionPick? previous, SelectionPick? hovered)
    {
        if (EditorVisuals is not { } visuals)
        {
            return;
        }

        if (hovered is { ComponentId: { } faceId } hit && !IsComponentSelected(hit.MeshId, faceId))
        {
            DocumentMesh mesh = Document.GetDocumentMesh(hit.MeshId);
            visuals.ShowFaceHover(
                new FaceHighlightVisual(mesh.Mesh, new FaceID(faceId), mesh.Transform)
            );
        }
        else
        {
            visuals.ShowFaceHover(null);
        }
    }

    public override bool TryGetPivot(TransformSpace space, out Transform3D pivot)
    {
        bool hasPivot = base.TryGetPivot(space, out pivot);
        if (hasPivot && space == TransformSpace.Local)
        {
            pivot.Basis = GetLocalBasis();
        }

        return hasPivot;
    }

    private Basis GetLocalBasis()
    {
        (Vector3 normal, bool useIndividualNormals) = GetReferenceNormal();
        if (normal == Vector3.Zero)
        {
            return Basis.Identity;
        }

        if (useIndividualNormals)
        {
            return CreateIndividualBasis(normal);
        }

        Vector3 reference = Mathf.Abs(normal.X) < 0.99f ? Vector3.Right : Vector3.Back;
        Vector3 xAxis = (reference - normal * reference.Dot(normal)).Normalized();
        return new Basis(xAxis, normal, xAxis.Cross(normal));
    }

    protected override Dictionary<
        (Guid MeshId, VertexID Vertex),
        (Basis Sum, int Count)
    >? GetGroupTranslationBases()
    {
        if (!GetReferenceNormal().UseIndividualNormals)
        {
            return null;
        }

        Dictionary<(Guid MeshId, VertexID Vertex), (Basis Sum, int Count)> bases = [];
        foreach (var face in GetSelectedFaceNormals())
        {
            Basis faceBasis = CreateIndividualBasis(face.Normal);
            foreach (HalfEdgeID halfEdge in face.Mesh.HalfEdges(face.Face))
            {
                AddVertexTranslationBasis(
                    bases,
                    face.MeshId,
                    face.Mesh.GetOrigin(halfEdge),
                    faceBasis
                );
            }
        }

        return bases;
    }

    private (Vector3 Normal, bool UseIndividualNormals) GetReferenceNormal()
    {
        Vector3 firstNormal = Vector3.Zero;
        Vector3 normalSum = Vector3.Zero;
        int normalCount = 0;
        foreach (var face in GetSelectedFaceNormals())
        {
            if (normalCount == 0)
            {
                firstNormal = face.Normal;
            }

            normalSum += face.Normal;
            normalCount++;
        }

        float length = normalSum.Length();
        return length > normalCount * 0.00001f
            ? (normalSum / length, false)
            : (firstNormal, normalCount > 1);
    }

    private IEnumerable<(
        Guid MeshId,
        HalfEdgeMesh Mesh,
        FaceID Face,
        Vector3 Normal
    )> GetSelectedFaceNormals()
    {
        foreach (MeshSelectionGroup selected in Selection.MeshSelections)
        {
            HalfEdgeMesh mesh = Document.GetMesh(selected.MeshId);
            Basis meshBasis = Document.GetMeshTransform(selected.MeshId).Basis;
            if (meshBasis.Determinant() == 0f)
            {
                continue;
            }

            // Transform each normal into world space before averaging its direction.
            Basis normalTransform = meshBasis.Inverse().Transposed();
            foreach (ulong componentId in selected.ComponentIds)
            {
                FaceID face = new(componentId);
                Vector3 faceNormal = GetWorldFaceNormal(mesh, face, normalTransform);
                if (!faceNormal.IsZeroApprox())
                {
                    yield return (selected.MeshId, mesh, face, faceNormal);
                }
            }
        }
    }

    private static Basis CreateIndividualBasis(Vector3 normal)
    {
        // Opposing side faces share an upward tangent and have opposite horizontal tangents.
        Vector3 reference = Mathf.Abs(normal.Y) < 0.99f ? Vector3.Up : Vector3.Back;
        Vector3 zAxis = (reference - normal * reference.Dot(normal)).Normalized();
        return new Basis(normal.Cross(zAxis), normal, zAxis);
    }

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

    public override void RefreshVisuals() =>
        EditorVisuals?.ShowMeshFaces(Document, Selection.MeshSelections);
}
