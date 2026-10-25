using System;
using System.IO;
using Godot;

namespace TREditor.GDExtension;

// Typed facade over the native TRMesh GDExtension resource.
// Keep all dynamic binding details here until proper generated bindings replace it.
public sealed class TRMesh
{
    private static readonly StringName NativeClassName = new("TRMesh");
    private static readonly StringName CreateBoxMethod = new("create_box");
    private static readonly StringName CreateCylinderMethod = new("create_cylinder");
    private static readonly StringName SerializeMethod = new("serialize");
    private static readonly StringName DeserializeMethod = new("deserialize");

    public Resource NativeResource { get; }

    public bool IsValid =>
        GodotObject.IsInstanceValid(NativeResource) && NativeResource.IsClass(NativeClassName);

    public TRMesh()
    {
        NativeResource = CreateNativeResource();
    }

    private TRMesh(Resource nativeResource)
    {
        NativeResource = nativeResource;
    }

    public static TRMesh CreateBox(BoxDescription description)
    {
        Vector3 size = description.Size;
        if (!size.IsFinite() || size.X <= 0 || size.Y <= 0 || size.Z <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Box size must have finite, positive components."
            );
        }

        Variant result = ClassDB.ClassCallStatic(NativeClassName, CreateBoxMethod, size);
        return FromFactoryResult(result, "box");
    }

    public static TRMesh CreateCylinder(CylinderDescription description)
    {
        if (!float.IsFinite(description.Radius) || description.Radius <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder radius must be finite and positive."
            );
        }
        if (!float.IsFinite(description.Height) || description.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder height must be finite and positive."
            );
        }
        if (description.RadialSegments < 3)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                "Cylinder radial segment count must be at least three."
            );
        }

        Variant result = ClassDB.ClassCallStatic(
            NativeClassName,
            CreateCylinderMethod,
            description.Radius,
            description.Height,
            description.RadialSegments
        );
        return FromFactoryResult(result, "cylinder");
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

    private static TRMesh FromFactoryResult(Variant result, string primitiveName)
    {
        GodotObject? instance = result.AsGodotObject();
        if (instance is Resource resource && resource.IsClass(NativeClassName))
        {
            return new TRMesh(resource);
        }

        instance?.Dispose();
        throw new InvalidOperationException(
            $"The native TRMesh factory could not create the {primitiveName}."
        );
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
