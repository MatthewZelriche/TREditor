using System;
using System.Buffers;

namespace TREditor.Mesh.Utils;

internal ref struct PooledBuffer<T>
    where T : unmanaged
{
    private T[]? _rented;
    private Span<T> _span;

    public PooledBuffer(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        _rented = ArrayPool<T>.Shared.Rent(length);
        _span = _rented.AsSpan(0, length);
    }

    public readonly Span<T> Span => _span;

    public void Dispose()
    {
        T[]? rented = _rented;
        _rented = null;
        _span = default;

        if (rented is not null)
        {
            ArrayPool<T>.Shared.Return(rented);
        }
    }
}
