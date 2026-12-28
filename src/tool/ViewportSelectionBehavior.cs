using System;
using System.Collections.Generic;
using Godot;

internal sealed class ViewportSelectionBehavior(
    Document document,
    CommandStack commands,
    SelectionState selection,
    PickingService picking,
    EditorVisualService? visuals,
    SelectionMode mode
)
{
    private readonly record struct PickedElement(Guid MeshId, ulong? ComponentId);

    private PickedElement? _hovered;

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
            if (!additive && !selection.IsEmpty)
            {
                commands.Execute(new SelectionChangedCommand(selection, []));
            }
            return;
        }

        if (additive)
        {
            AddToSelection(hit);
        }
        else if (!IsOnlySelected(hit))
        {
            commands.Execute(new SelectionChangedCommand(selection, [CreateSelectionGroup(hit)]));
        }
    }

    public bool IsSelected(Guid meshId)
    {
        foreach (MeshSelectionGroup selected in selection.MeshSelections)
        {
            if (selected.MeshId == meshId)
            {
                return true;
            }
        }
        return false;
    }

    public void RefreshVisuals()
    {
        switch (mode)
        {
            case SelectionMode.Object:
                visuals?.ClearComponentHighlights();
                break;
            case SelectionMode.Vertex:
                visuals?.ShowMeshVertices(document, IsActive);
                break;
            case SelectionMode.Edge:
                visuals?.ShowEdgeHighlights(IsActive);
                break;
            case SelectionMode.Face:
                visuals?.ShowMeshFaces(document, selection.MeshSelections);
                break;
        }
    }

    private PickedElement? Pick(Ray ray, ComponentPickQuery? componentPick)
    {
        if (mode == SelectionMode.Object)
        {
            return picking.PickObject(ray) is { } mesh
                ? new PickedElement(mesh.MeshId, null)
                : null;
        }

        ComponentHitResult? result =
            mode == SelectionMode.Face ? picking.PickFace(ray)
            : componentPick is { } query ? picking.PickComponent(query, mode)
            : null;
        return result is { } hit ? new PickedElement(hit.MeshId, hit.ComponentId) : null;
    }

    private void UpdateHover(Ray? ray, ComponentPickQuery? componentPick)
    {
        if (mode != SelectionMode.Object && visuals is not null)
        {
            SetHover(ray is { } pickingRay ? Pick(pickingRay, componentPick) : null);
        }
    }

    public void ClearHover() => SetHover(null);

    private void SetHover(PickedElement? hovered)
    {
        if (_hovered == hovered)
        {
            return;
        }

        PickedElement? previous = _hovered;
        _hovered = hovered;
        if (mode != SelectionMode.Face)
        {
            UpdateHighlight(previous);
            UpdateHighlight(hovered);
        }
        else if (
            hovered is { ComponentId: { } faceId } hit
            && !IsComponentSelected(hit.MeshId, faceId)
        )
        {
            DocumentMesh mesh = document.GetDocumentMesh(hit.MeshId);
            visuals?.ShowFaceHover(
                new FaceHighlightVisual(mesh.Mesh, new FaceID(faceId), mesh.Transform)
            );
        }
        else
        {
            visuals?.ShowFaceHover(null);
        }
    }

    private void UpdateHighlight(PickedElement? pick)
    {
        if (pick is { ComponentId: { } id } hit)
        {
            visuals?.SetComponentHighlightActive(mode, hit.MeshId, id, IsActive(hit.MeshId, id));
        }
    }

    private bool IsActive(Guid meshId, ulong componentId) =>
        _hovered == new PickedElement(meshId, componentId)
        || IsComponentSelected(meshId, componentId);

    private bool IsComponentSelected(Guid meshId, ulong componentId)
    {
        foreach (MeshSelectionGroup selected in selection.MeshSelections)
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

    private MeshSelectionGroup CreateSelectionGroup(PickedElement hit)
    {
        return hit.ComponentId is { } componentId
            ? new MeshSelectionGroup(hit.MeshId, new[] { componentId })
            : new MeshSelectionGroup(hit.MeshId);
    }

    private bool IsOnlySelected(PickedElement hit)
    {
        if (
            selection.MeshSelections.Length != 1
            || selection.MeshSelections[0].MeshId != hit.MeshId
        )
        {
            return false;
        }

        return hit.ComponentId is { } componentId
            ? selection.MeshSelections[0].ComponentIds.Length == 1
                && selection.MeshSelections[0].ComponentIds[0] == componentId
            : selection.MeshSelections[0].ComponentIds.Length == 0;
    }

    private void AddToSelection(PickedElement hit)
    {
        List<MeshSelectionGroup> combined = [];
        bool foundMesh = false;
        foreach (MeshSelectionGroup selected in selection.MeshSelections)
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

        commands.Execute(new SelectionChangedCommand(selection, combined));
    }
}
