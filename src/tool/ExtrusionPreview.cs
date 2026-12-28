using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Godot;
using TREditor.Mesh;

internal sealed class ExtrusionPreview(
    Document document,
    DocumentSceneSynchronizer scene,
    EditorVisualService? visuals,
    SelectionMode mode,
    ImmutableArray<MeshSelectionGroup> groups,
    ComponentTranslation translation
) : IDisposable
{
    private readonly Dictionary<Guid, HalfEdgeMesh> _meshes = [];
    private readonly bool _canExtrude =
        !groups.IsEmpty && (mode != SelectionMode.Edge || HasOnlyBoundaryEdges(document, groups));
    private ComponentExtrusion[]? _extrusions;

    public Command? CreateCommand(SelectionState selection) =>
        _extrusions is { } extrusions
            ? new ExtrudeComponentsCommand(document, selection, extrusions)
            : null;

    public void Update(Transform3D pivot)
    {
        if (!_canExtrude)
        {
            return;
        }

        if (translation.GetWorldOffset(pivot).IsZeroApprox())
        {
            Clear();
            return;
        }

        ComponentExtrusion[] extrusions = new ComponentExtrusion[groups.Length];
        for (int index = 0; index < extrusions.Length; index++)
        {
            MeshSelectionGroup group = groups[index];
            List<VertexPositionBefore> vertices = translation.Vertices[group.MeshId];
            Dictionary<VertexID, Vector3> positions = new(vertices.Count);
            ComponentTranslation.MeshTranslation meshTranslation = translation.GetMeshTranslation(
                document.GetMeshTransform(group.MeshId),
                pivot
            );
            foreach (VertexPositionBefore vertex in vertices)
            {
                positions.Add(
                    vertex.Vertex,
                    translation.GetTranslatedPosition(group.MeshId, vertex, meshTranslation)
                );
            }
            extrusions[index] = new ComponentExtrusion(group, positions);
        }
        Show(extrusions);
    }

    private void Show(ComponentExtrusion[] extrusions)
    {
        MeshRecording[] recordings = new MeshRecording[extrusions.Length];
        try
        {
            for (int index = 0; index < extrusions.Length; index++)
            {
                ComponentExtrusion extrusion = extrusions[index];
                if (!_meshes.TryGetValue(extrusion.MeshId, out HalfEdgeMesh? mesh))
                {
                    mesh = document.GetMesh(extrusion.MeshId).Copy();
                    _meshes.Add(extrusion.MeshId, mesh);
                }

                recordings[index] = mesh.BeginRecording();
                if (!extrusion.TryApply(mesh, mode))
                {
                    Clear();
                    return;
                }
            }

            foreach (ComponentExtrusion extrusion in extrusions)
            {
                scene.ShowGeometryPreview(extrusion.MeshId, _meshes[extrusion.MeshId]);
            }
            if (mode == SelectionMode.Face)
            {
                visuals?.ShowMeshFaces(document, groups);
            }
            _extrusions = extrusions;
        }
        finally
        {
            foreach (MeshRecording? recording in recordings)
            {
                recording?.Dispose();
            }
        }
    }

    private void Clear()
    {
        if (_extrusions is { } extrusions)
        {
            foreach (ComponentExtrusion extrusion in extrusions)
            {
                scene.ClearGeometryPreview(extrusion.MeshId);
            }
            if (mode == SelectionMode.Face)
            {
                visuals?.ShowMeshFaces(document, groups);
            }
            _extrusions = null;
        }
    }

    public void Dispose()
    {
        Clear();
        foreach (HalfEdgeMesh mesh in _meshes.Values)
        {
            mesh.Dispose();
        }
        _meshes.Clear();
    }

    private static bool HasOnlyBoundaryEdges(
        Document document,
        ImmutableArray<MeshSelectionGroup> groups
    )
    {
        foreach (MeshSelectionGroup group in groups)
        {
            HalfEdgeMesh mesh = document.GetMesh(group.MeshId);
            foreach (ulong edgeId in group.ComponentIds)
            {
                if (!mesh.GetBoundaryHalfEdge(new HalfEdgeID(edgeId)).IsValid)
                {
                    return false;
                }
            }
        }
        return true;
    }
}
