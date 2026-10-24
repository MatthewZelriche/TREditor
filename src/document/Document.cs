using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TREditor.GDExtension;
using GodotDictionary = Godot.Collections.Dictionary;

// The persistent, authoritative state of an editor scene.
public partial class Document
{
    private const int CurrentFormatVersion = 1;

    // All live TRMesh resources in the scene, keyed by their stable identifiers.
    private Dictionary<Guid, TRMesh> Meshes { get; } = [];

    // Adds a mesh and returns the identifier assigned to it.
    public Guid AddMesh(TRMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (!mesh.IsValid)
        {
            throw new ArgumentException("The resource must be a live TRMesh.", nameof(mesh));
        }

        Guid id = Guid.NewGuid();
        Meshes.Add(id, mesh);
        return id;
    }

    // Gets the mesh with the specified identifier.
    public TRMesh GetMesh(Guid id)
    {
        return Meshes[id];
    }

    // Serializes this document to path.
    public void Serialize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        GodotDictionary serializedMeshes = [];
        foreach ((Guid id, TRMesh mesh) in Meshes)
        {
            serializedMeshes[id.ToString("D")] = mesh.Serialize();
        }

        GodotDictionary serializedDocument = new()
        {
            ["formatVersion"] = CurrentFormatVersion,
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

        Document document = new();
        GodotDictionary serializedMeshes = meshesValue.AsGodotDictionary();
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

            Variant meshValue = serializedMeshes[idValue];
            if (meshValue.VariantType != Variant.Type.PackedByteArray)
            {
                throw new InvalidDataException(
                    $"Mesh {id} does not contain binary half-edge data."
                );
            }

            if (!document.Meshes.TryAdd(id, TRMesh.FromSerializedData(meshValue.AsByteArray())))
            {
                throw new InvalidDataException($"The document contains duplicate mesh GUID {id}.");
            }
        }

        return document;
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
