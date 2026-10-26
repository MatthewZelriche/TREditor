using System;
using Godot;

namespace TREditor.GDExtension;

// Typed facade over the native TRMeshInstance3D GDExtension node.
// Keep all dynamic binding details here until proper generated bindings replace it.
public sealed class TRMeshInstance3D
{
    private static readonly StringName NativeClassName = new("TRMeshInstance3D");
    private static readonly StringName SourceProperty = new("source");

    public MeshInstance3D NativeNode { get; }

    public StringName Name
    {
        get => NativeNode.Name;
        set => NativeNode.Name = value;
    }

    public Transform3D Transform
    {
        get => NativeNode.Transform;
        set => NativeNode.Transform = value;
    }

    public TRMeshInstance3D(TRMesh source)
    {
        ArgumentNullException.ThrowIfNull(source);
        NativeNode = CreateNativeNode();
        SetSource(source);
    }

    public void SetSource(TRMesh source)
    {
        ArgumentNullException.ThrowIfNull(source);
        NativeNode.Set(SourceProperty, source.NativeResource);
    }

    private static MeshInstance3D CreateNativeNode()
    {
        Variant instanceValue = ClassDB.Instantiate(NativeClassName);
        GodotObject? instance = instanceValue.AsGodotObject();
        if (instance is MeshInstance3D meshInstance)
        {
            return meshInstance;
        }

        instance?.Dispose();
        throw new InvalidOperationException(
            "The native TRMeshInstance3D node is unavailable. Ensure the TRMesh GDExtension is loaded."
        );
    }
}
