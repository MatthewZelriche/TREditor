using System;
using System.Collections.Generic;
using System.IO;
using TREditor.Mesh;

internal sealed class MaterialTable
{
    public const uint DefaultMaterialId = 0;

    // Assigned IDs are one-based indexes and stay stable for history.
    private readonly List<string> _keys = [];
    private readonly Dictionary<string, uint> _idsByKey = new(StringComparer.Ordinal);

    public uint GetOrAddId(string key)
    {
        if (!IsMaterialKey(key))
        {
            throw new ArgumentException(
                "A material key must be a normalized relative path.",
                nameof(key)
            );
        }

        return _idsByKey.TryGetValue(key, out uint id) ? id : Add(key);
    }

    public string? GetKey(uint id) => id == DefaultMaterialId ? null : _keys[(int)(id - 1)];

    public uint FindUnknownMaterialId(HalfEdgeMesh mesh)
    {
        uint materialCount = (uint)_keys.Count;
        foreach (FaceID face in mesh.Faces())
        {
            uint id = mesh.GetFaceMaterialId(face);
            if (id > materialCount)
            {
                return id;
            }
        }

        return DefaultMaterialId;
    }

    internal string[] GetKeysInIdOrder() => [.. _keys];

    internal static MaterialTable FromKeys(ReadOnlySpan<string> keys)
    {
        MaterialTable table = new();
        foreach (string key in keys)
        {
            if (!IsMaterialKey(key))
            {
                throw new InvalidDataException("The document contains an invalid material key.");
            }
            if (table._idsByKey.ContainsKey(key))
            {
                throw new InvalidDataException(
                    $"The document contains duplicate material key '{key}'."
                );
            }
            table.Add(key);
        }

        return table;
    }

    private uint Add(string key)
    {
        uint id = (uint)_keys.Count + 1;
        _idsByKey.Add(key, id);
        _keys.Add(key);
        return id;
    }

    private static bool IsMaterialKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.AsSpan().IndexOfAny('\\', ':', '\0') >= 0)
        {
            return false;
        }

        foreach (string segment in key.Split('/'))
        {
            if (segment is "" or "." or "..")
            {
                return false;
            }
        }

        return true;
    }
}
