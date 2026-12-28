using System;
using System.Runtime.InteropServices;

namespace TREditor.Mesh.Storage;

internal sealed unsafe class NativeList<T> : IDisposable
    where T : unmanaged
{
    private T* _items;

    // Reported to the GC as memory pressure, since it cannot see native allocations otherwise.
    private long _allocatedBytes;
    private bool _disposed;

    public int Count { get; private set; }
    public int Capacity { get; private set; }
    public bool IsEmpty => Count == 0;

    public T* Data
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _items;
        }
    }

    public NativeList() { }

    public NativeList(int capacity)
    {
        Reserve(capacity);
    }

    ~NativeList()
    {
        Release();
    }

    public T* Add()
    {
        EnsureCapacity(checked(Count + 1));
        T* item = _items + Count;
        *item = default;
        Count++;
        return item;
    }

    public T* Add(T value)
    {
        EnsureCapacity(checked(Count + 1));
        T* item = _items + Count;
        *item = value;
        Count++;
        return item;
    }

    public void RemoveLast()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Count == 0)
        {
            throw new InvalidOperationException("Cannot remove an item from an empty native list.");
        }

        Count--;
        _items[Count] = default;
    }

    public T* Get(int index)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _items + index;
    }

    public Span<T> AsSpan()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new Span<T>(_items, Count);
    }

    public ReadOnlySpan<T> AsReadOnlySpan()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ReadOnlySpan<T>(_items, Count);
    }

    public void Reserve(int capacity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (capacity <= Capacity)
        {
            return;
        }

        nuint byteCount = checked((nuint)capacity * (nuint)sizeof(T));
        T* replacement = (T*)NativeMemory.Alloc(byteCount);
        if (replacement is null)
        {
            throw new OutOfMemoryException();
        }

        if (Count != 0)
        {
            new ReadOnlySpan<T>(_items, Count).CopyTo(new Span<T>(replacement, capacity));
        }

        GC.AddMemoryPressure((long)byteCount);
        FreeItems();
        _items = replacement;
        _allocatedBytes = (long)byteCount;
        Capacity = capacity;
    }

    public void EnsureCapacity(int required)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(required);
        if (required <= Capacity)
        {
            return;
        }

        int half = Capacity / 2;
        int geometric = Capacity > int.MaxValue - half ? int.MaxValue : Capacity + half;
        Reserve(Math.Max(required, geometric));
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AsSpan().Clear();
        Count = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Release();
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        FreeItems();
        Count = 0;
        Capacity = 0;
        _disposed = true;
    }

    private void FreeItems()
    {
        NativeMemory.Free(_items);
        _items = null;
        if (_allocatedBytes != 0)
        {
            GC.RemoveMemoryPressure(_allocatedBytes);
            _allocatedBytes = 0;
        }
    }
}
