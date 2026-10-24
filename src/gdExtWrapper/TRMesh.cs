using System;
using System.IO;
using Godot;

namespace TREditor.GDExtension;

// Typed facade over the native TRMesh GDExtension resource.
// Keep all dynamic binding details here until proper generated bindings replace it.
public sealed class TRMesh
{
    private static readonly StringName NativeClassName = new("TRMesh");
    private static readonly StringName SerializeMethod = new("serialize");
    private static readonly StringName DeserializeMethod = new("deserialize");

    public Resource NativeResource { get; }

    public bool IsValid =>
        GodotObject.IsInstanceValid(NativeResource) && NativeResource.IsClass(NativeClassName);

    public TRMesh()
    {
        NativeResource = CreateNativeResource();
    }

    public byte[] Serialize()
    {
        EnsureValid();

        Variant result = NativeResource.Call(SerializeMethod);
        if (result.VariantType != Variant.Type.PackedByteArray)
        {
            throw new InvalidOperationException(
                "The native TRMesh serializer did not return binary data."
            );
        }

        byte[] data = result.AsByteArray();
        if (data.Length == 0)
        {
            throw new InvalidOperationException("The native TRMesh serializer failed.");
        }

        return data;
    }

    public void Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        EnsureValid();

        Variant binaryData = data;
        Variant result = NativeResource.Call(DeserializeMethod, binaryData);
        if (result.VariantType != Variant.Type.Int || (Error)result.AsInt64() != Error.Ok)
        {
            throw new InvalidDataException("The native TRMesh data is invalid.");
        }
    }

    public static TRMesh FromSerializedData(byte[] data)
    {
        TRMesh mesh = new();
        mesh.Deserialize(data);
        return mesh;
    }

    private static Resource CreateNativeResource()
    {
        Variant instanceValue = ClassDB.Instantiate(NativeClassName);
        GodotObject? instance = instanceValue.AsGodotObject();
        if (instance is Resource resource)
        {
            return resource;
        }

        instance?.Dispose();
        throw new InvalidOperationException(
            "The native TRMesh resource is unavailable. Ensure the TRMesh GDExtension is loaded."
        );
    }

    private void EnsureValid()
    {
        if (!IsValid)
        {
            throw new InvalidOperationException("The native TRMesh resource is no longer valid.");
        }
    }
}
