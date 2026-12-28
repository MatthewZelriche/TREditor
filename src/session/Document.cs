using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TREditor.Mesh;
using GodotDictionary = Godot.Collections.Dictionary;

// Meshes may be shared with the command history, so the document never disposes them.
// Instead we rely on the underlying NativeLists's finalizer to clean up the memory.
// TODO: In the future we will want a more robust method for deterministically freeing
// memory.
internal readonly record struct DocumentMesh(HalfEdgeMesh Mesh, Transform3D Transform);

public enum DocumentMeshChangeKind
{
    Added,
    Removed,
    Geometry,
    Transform,
    Surface,
}

public readonly record struct DocumentMeshChange(Guid MeshId, DocumentMeshChangeKind Kind);

// The persistent, authoritative state of an editor session.
public partial class Document
{
    private const int CurrentFormatVersion = 2;

    // All meshes in the scene, keyed by their stable identifiers.
    private Dictionary<Guid, DocumentMesh> Meshes { get; } = [];

    internal MaterialTable Materials { get; }

    public event Action<DocumentMeshChange>? MeshChanged;

    public int MeshCount => Meshes.Count;

    public Document()
        : this(new MaterialTable()) { }

    private Document(MaterialTable materials) => Materials = materials;

    // Adds a mesh and returns the identifier assigned to it.
    internal Guid AddMesh(HalfEdgeMesh mesh, Transform3D transform)
    {
        Guid id = Guid.NewGuid();
        AddMesh(id, mesh, transform);
        return id;
    }

    internal void AddMesh(Guid id, HalfEdgeMesh mesh, Transform3D transform)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        Meshes.Add(id, new DocumentMesh(mesh, transform));
        MeshChanged?.Invoke(new DocumentMeshChange(id, DocumentMeshChangeKind.Added));
    }

    public bool RemoveMesh(Guid id)
    {
        if (!Meshes.Remove(id))
        {
            return false;
        }

        MeshChanged?.Invoke(new DocumentMeshChange(id, DocumentMeshChangeKind.Removed));
        return true;
    }

    // Gets the mesh with the specified identifier.
    internal HalfEdgeMesh GetMesh(Guid id)
    {
        return Meshes[id].Mesh;
    }

    internal HalfEdgeMesh? FindMesh(Guid id) =>
        Meshes.TryGetValue(id, out DocumentMesh mesh) ? mesh.Mesh : null;

    public Transform3D GetMeshTransform(Guid id)
    {
        return Meshes[id].Transform;
    }

    public void SetMeshTransform(Guid id, Transform3D transform)
    {
        DocumentMesh mesh = Meshes[id];
        Meshes[id] = mesh with { Transform = transform };
        MeshChanged?.Invoke(new DocumentMeshChange(id, DocumentMeshChangeKind.Transform));
    }

    public void MarkMeshGeometryDirty(Guid id) =>
        MarkMeshDirty(id, DocumentMeshChangeKind.Geometry);

    // Use for material and corner UV edits that leave positions and topology intact.
    public void MarkMeshSurfaceDirty(Guid id) => MarkMeshDirty(id, DocumentMeshChangeKind.Surface);

    private void MarkMeshDirty(Guid id, DocumentMeshChangeKind kind)
    {
        if (!Meshes.ContainsKey(id))
        {
            throw new KeyNotFoundException($"The document does not contain mesh {id}.");
        }

        MeshChanged?.Invoke(new DocumentMeshChange(id, kind));
    }

    internal DocumentMesh GetDocumentMesh(Guid id)
    {
        return Meshes[id];
    }

    internal IEnumerable<KeyValuePair<Guid, DocumentMesh>> GetMeshes()
    {
        return Meshes;
    }

    // Serializes this document to path.
    public void Serialize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        GodotDictionary serializedMeshes = [];
        foreach ((Guid id, DocumentMesh mesh) in Meshes)
        {
            uint unknownMaterialId = Materials.FindUnknownMaterialId(mesh.Mesh);
            if (unknownMaterialId != 0)
            {
                throw new InvalidOperationException(
                    $"Mesh {id} references unknown material ID {unknownMaterialId}."
                );
            }
            serializedMeshes[id.ToString("D")] = new GodotDictionary
            {
                ["data"] = mesh.Mesh.Serialize(),
                ["transform"] = mesh.Transform,
            };
        }

        GodotDictionary serializedDocument = new()
        {
            ["formatVersion"] = CurrentFormatVersion,
            ["materials"] = Materials.GetKeysInIdOrder(),
            ["meshes"] = serializedMeshes,
        };

        using Godot.FileAccess? file =
            Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write)
            ?? throw new IOException(
                $"Could not open document for writing: {Godot.FileAccess.GetOpenError()}."
            );

        file.StoreVar(serializedDocument, fullObjects: false);
        if (file.GetError() != Error.Ok)
        {
            throw new IOException($"Could not write document: {file.GetError()}.");
        }
    }

    // Deserializes a document from path.
    public static Document Deserialize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using Godot.FileAccess? file =
            Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new IOException(
                $"Could not open document for reading: {Godot.FileAccess.GetOpenError()}."
            );

        Variant root = file.GetVar(allowObjects: false);
        if (file.GetError() != Error.Ok)
        {
            throw new InvalidDataException($"Could not read document: {file.GetError()}.");
        }

        if (root.VariantType != Variant.Type.Dictionary)
        {
            throw new InvalidDataException("The file does not contain a document dictionary.");
        }

        GodotDictionary serializedDocument = root.AsGodotDictionary();
        Variant versionValue = GetRequiredValue(serializedDocument, "formatVersion");
        if (versionValue.VariantType != Variant.Type.Int)
        {
            throw new InvalidDataException("The document format version is not an integer.");
        }

        long formatVersion = versionValue.AsInt64();
        if (formatVersion != CurrentFormatVersion)
        {
            throw new InvalidDataException(
                $"Unsupported document format version {formatVersion}. "
                    + $"Expected version {CurrentFormatVersion}."
            );
        }

        Variant meshesValue = GetRequiredValue(serializedDocument, "meshes");
        if (meshesValue.VariantType != Variant.Type.Dictionary)
        {
            throw new InvalidDataException("The document mesh collection is not a dictionary.");
        }

        Variant materialsValue = GetRequiredValue(serializedDocument, "materials");
        if (materialsValue.VariantType != Variant.Type.PackedStringArray)
        {
            throw new InvalidDataException("The document material table is not a string array.");
        }

        Document document = new(MaterialTable.FromKeys(materialsValue.AsStringArray()));
        try
        {
            document.ReadMeshes(meshesValue.AsGodotDictionary());
        }
        catch
        {
            foreach (DocumentMesh mesh in document.Meshes.Values)
            {
                mesh.Mesh.Dispose();
            }
            throw;
        }

        return document;
    }

    private void ReadMeshes(GodotDictionary serializedMeshes)
    {
        foreach (Variant idValue in serializedMeshes.Keys)
        {
            if (
                idValue.VariantType != Variant.Type.String
                || !Guid.TryParse(idValue.AsString(), out Guid id)
                || id == Guid.Empty
            )
            {
                throw new InvalidDataException($"'{idValue}' is not a valid mesh GUID.");
            }
            if (Meshes.ContainsKey(id))
            {
                throw new InvalidDataException($"The document contains duplicate mesh GUID {id}.");
            }

            Variant meshValue = serializedMeshes[idValue];
            if (meshValue.VariantType != Variant.Type.Dictionary)
            {
                throw new InvalidDataException($"Mesh {id} is not a dictionary.");
            }

            GodotDictionary serializedMesh = meshValue.AsGodotDictionary();
            Variant dataValue = GetRequiredMeshValue(serializedMesh, "data", id);
            if (dataValue.VariantType != Variant.Type.PackedByteArray)
            {
                throw new InvalidDataException(
                    $"Mesh {id} does not contain binary half-edge data."
                );
            }

            Variant transformValue = GetRequiredMeshValue(serializedMesh, "transform", id);
            if (transformValue.VariantType != Variant.Type.Transform3D)
            {
                throw new InvalidDataException($"Mesh {id} does not contain a valid transform.");
            }

            HalfEdgeMesh mesh = HalfEdgeMesh.Deserialize(dataValue.AsByteArray());
            uint unknownMaterialId = Materials.FindUnknownMaterialId(mesh);
            if (unknownMaterialId != 0)
            {
                mesh.Dispose();
                throw new InvalidDataException(
                    $"Mesh {id} references unknown material ID {unknownMaterialId}."
                );
            }
            Meshes.Add(id, new DocumentMesh(mesh, transformValue.AsTransform3D()));
        }
    }

    private static Variant GetRequiredMeshValue(GodotDictionary serializedMesh, string key, Guid id)
    {
        if (!serializedMesh.TryGetValue(key, out Variant value))
        {
            throw new InvalidDataException($"Mesh {id} is missing '{key}'.");
        }

        return value;
    }

    private static Variant GetRequiredValue(GodotDictionary dictionary, string key)
    {
        if (!dictionary.TryGetValue(key, out Variant value))
        {
            throw new InvalidDataException($"The document is missing '{key}'.");
        }

        return value;
    }
}
