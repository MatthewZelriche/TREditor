using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace TREditor.Mesh.Storage;

internal readonly struct SlotHandle<TTag>
    : IEquatable<SlotHandle<TTag>>,
        IComparable<SlotHandle<TTag>>
{
    // Stores slot index + 1. 0 represents invalid, to match C# default initialization
    private readonly uint _encoded;

    public static SlotHandle<TTag> Invalid => default;

    public bool IsValid => _encoded != 0;
    public ulong Value => IsValid ? _encoded - 1UL : ulong.MaxValue;

    internal int SlotIndex
    {
        get
        {
            Debug.Assert(IsValid);
            return checked((int)(_encoded - 1));
        }
    }

    public SlotHandle(ulong value)
    {
        Debug.Assert(value < int.MaxValue || value == ulong.MaxValue);
        _encoded = unchecked((uint)(value + 1));
    }

    internal static SlotHandle<TTag> FromSlotIndex(int index)
    {
        Debug.Assert(index >= 0);
        return new SlotHandle<TTag>(checked((ulong)index));
    }

    public bool Equals(SlotHandle<TTag> other)
    {
        return _encoded == other._encoded;
    }

    public int CompareTo(SlotHandle<TTag> other)
    {
        return _encoded.CompareTo(other._encoded);
    }

    public override bool Equals(object? obj)
    {
        return obj is SlotHandle<TTag> other && Equals(other);
    }

    public override int GetHashCode()
    {
        return _encoded.GetHashCode();
    }

    public override string ToString()
    {
        return IsValid ? Value.ToString() : "Invalid";
    }

    public static bool operator ==(SlotHandle<TTag> left, SlotHandle<TTag> right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(SlotHandle<TTag> left, SlotHandle<TTag> right)
    {
        return !left.Equals(right);
    }
}

internal sealed unsafe class SlotMap<TTag, T> : IDisposable
    where T : unmanaged
{
    private const int FreeListEnd = -1;

    private readonly NativeList<T> _rows;
    private int[] _denseToSparse = [];
    private int[] _sparseToDense = [];
    private int _slotCount;
    private int _freeHead = FreeListEnd;
    private bool _disposed;

    private List<StructuralEdit> _structure = [];
    private List<SavedRow> _savedRows = [];
    private bool[] _touched = [];
    private int _touchedCount;
    private bool _isRecording;

    public int Count => _rows.Count;
    public int SlotCount => _slotCount;
    public int Capacity =>
        Math.Min(_rows.Capacity, Math.Min(_denseToSparse.Length, _sparseToDense.Length));
    public bool IsEmpty => Count == 0;
    public bool IsRecording => _isRecording;

    public SlotMap()
    {
        _rows = new NativeList<T>();
    }

    public SlotMap(int capacity)
        : this()
    {
        Reserve(capacity);
    }

    public SlotHandle<TTag> Add()
    {
        return Add(default);
    }

    public SlotHandle<TTag> Add(T row)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCapacity(checked(Count + 1));
        _rows.Add(row);

        // Set book-keeping info
        int previousSlotCount = _slotCount;
        bool reuseSparseSlot = _freeHead != FreeListEnd;
        int denseIndex = Count - 1;
        int sparseIndex;
        if (reuseSparseSlot)
        {
            sparseIndex = _freeHead;
            int freeEntry = _sparseToDense[sparseIndex];
            Debug.Assert(IsFree(freeEntry));
            _freeHead = DecodeFree(freeEntry);
            _sparseToDense[sparseIndex] = denseIndex;
        }
        else
        {
            sparseIndex = _slotCount;
            _sparseToDense[_slotCount] = denseIndex;
            _slotCount++;
        }
        _denseToSparse[denseIndex] = sparseIndex;

        SlotHandle<TTag> handle = SlotHandle<TTag>.FromSlotIndex(sparseIndex);

        // Mutation complete, we can record now
        RecordInsert(handle, _slotCount != previousSlotCount);
        return handle;
    }

    public bool Remove(SlotHandle<TTag> handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int denseIndex = FindDenseIndex(handle);
        if (denseIndex < 0)
        {
            return false;
        }

        Capture(handle);
        int sparseIndex = handle.SlotIndex;
        int lastDenseIndex = Count - 1;
        if (denseIndex != lastDenseIndex)
        {
            *_rows.Get(denseIndex) = *_rows.Get(lastDenseIndex);

            int movedSparseIndex = _denseToSparse[lastDenseIndex];
            _denseToSparse[denseIndex] = movedSparseIndex;
            _sparseToDense[movedSparseIndex] = denseIndex;
        }

        _rows.RemoveLast();
        _denseToSparse[lastDenseIndex] = 0;
        _sparseToDense[sparseIndex] = EncodeFree(_freeHead);
        _freeHead = sparseIndex;

        RecordRemove(denseIndex);
        return true;
    }

    public bool Contains(SlotHandle<TTag> handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return FindDenseIndex(handle) >= 0;
    }

    public T* Get(SlotHandle<TTag> handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int denseIndex = FindDenseIndex(handle);
        return denseIndex < 0 ? null : _rows.Get(denseIndex);
    }

    public T* GetMutable(SlotHandle<TTag> handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int denseIndex = FindDenseIndex(handle);
        if (denseIndex < 0)
        {
            return null;
        }

        Capture(handle);
        return _rows.Get(denseIndex);
    }

    public SlotHandle<TTag> HandleAt(int denseIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Debug.Assert((uint)denseIndex < (uint)Count);
        return SlotHandle<TTag>.FromSlotIndex(_denseToSparse[denseIndex]);
    }

    public ReadOnlySpan<T> AsReadOnlySpan()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _rows.AsReadOnlySpan();
    }

    internal void CopyTo(SlotMap<TTag, T> destination)
    {
        Debug.Assert(!_isRecording && destination._slotCount == 0 && !destination._isRecording);
        destination.Reserve(_slotCount);
        foreach (T row in _rows.AsReadOnlySpan())
        {
            destination._rows.Add(row);
        }
        Array.Copy(_denseToSparse, destination._denseToSparse, Count);
        Array.Copy(_sparseToDense, destination._sparseToDense, _slotCount);
        destination._slotCount = _slotCount;
        destination._freeHead = _freeHead;
    }

    // Warning: Very expensive memory wise when called during a recording
    public Span<T> AsSpanMutable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CaptureAll();
        return _rows.AsSpan();
    }

    public void Reserve(int capacity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (capacity <= Capacity)
        {
            return;
        }

        if (_denseToSparse.Length < capacity)
        {
            Array.Resize(ref _denseToSparse, capacity);
        }
        if (_sparseToDense.Length < capacity)
        {
            Array.Resize(ref _sparseToDense, capacity);
        }
        _rows.Reserve(capacity);
    }

    public void EnsureCapacity(int required)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(required);
        if (required <= Capacity)
        {
            return;
        }

        int current = Capacity;
        int half = current / 2;
        int geometric = current > int.MaxValue - half ? int.MaxValue : current + half;
        Reserve(Math.Max(required, geometric));
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isRecording)
        {
            throw new InvalidOperationException(
                "Clear is not supported while the slot map is recording."
            );
        }

        _rows.Clear();
        Array.Clear(_denseToSparse, 0, _slotCount);
        Array.Clear(_sparseToDense, 0, _slotCount);
        _slotCount = 0;
        _freeHead = FreeListEnd;
    }

    public void BeginRecording()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isRecording)
        {
            throw new InvalidOperationException("The slot map is already recording.");
        }

        EnsureTouchedCapacity(_slotCount);
        Array.Clear(_touched, 0, _slotCount);
        _touchedCount = _slotCount;
        _structure.Clear();
        _savedRows.Clear();
        _isRecording = true;
    }

    public Patch CommitRecording()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isRecording)
        {
            throw new InvalidOperationException("The slot map is not recording.");
        }

        Patch patch = new(_structure, _savedRows);
        _structure = [];
        _savedRows = [];
        EndRecording();
        return patch;
    }

    public void RollbackRecording()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isRecording)
        {
            throw new InvalidOperationException("The slot map is not recording.");
        }

        Patch patch = new(_structure, _savedRows);
        _structure = [];
        _savedRows = [];
        EndRecording();
        Revert(patch);
    }

    public void CancelRecording()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isRecording)
        {
            throw new InvalidOperationException("The slot map is not recording.");
        }
        if (_structure.Count != 0 || _savedRows.Count != 0)
        {
            throw new InvalidOperationException("A recording with edits cannot be cancelled.");
        }

        EndRecording();
    }

    public void Revert(Patch patch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(patch);
        if (_isRecording)
        {
            throw new InvalidOperationException("A patch cannot be reverted while recording.");
        }

        for (int index = patch.Structure.Count - 1; index >= 0; index--)
        {
            StructuralEdit edit = patch.Structure[index];
            if (edit.Kind == EditKind.Remove)
            {
                UndoRemove(edit.Value);
                continue;
            }

            for (int remaining = edit.Value; remaining > 0; remaining--)
            {
                UndoInsert(edit.Grew);
            }
        }

        foreach (SavedRow saved in patch.SavedRows)
        {
            T* row = Get(saved.Handle);
            Debug.Assert(row is not null);
            *row = saved.Row;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _rows.Dispose();
        _denseToSparse = [];
        _sparseToDense = [];
        _structure.Clear();
        _savedRows.Clear();
        _touched = [];
        _touchedCount = 0;
        _slotCount = 0;
        _freeHead = FreeListEnd;
        _isRecording = false;
        _disposed = true;
    }

    private int FindDenseIndex(SlotHandle<TTag> handle)
    {
        if (!handle.IsValid)
        {
            return -1;
        }

        int sparseIndex = handle.SlotIndex;
        if ((uint)sparseIndex >= (uint)_slotCount)
        {
            return -1;
        }

        int sparseEntry = _sparseToDense[sparseIndex];
        return IsFree(sparseEntry) ? -1 : sparseEntry;
    }

    private void RecordInsert(SlotHandle<TTag> handle, bool grew)
    {
        if (!_isRecording)
        {
            return;
        }

        int sparseIndex = handle.SlotIndex;
        if (grew)
        {
            Debug.Assert(sparseIndex == _touchedCount);
            EnsureTouchedCapacity(checked(_touchedCount + 1));
            _touched[_touchedCount] = true;
            _touchedCount++;
        }
        else
        {
            Debug.Assert((uint)sparseIndex < (uint)_touchedCount);
            _touched[sparseIndex] = true;
        }

        if (_structure.Count != 0)
        {
            StructuralEdit last = _structure[^1];
            if (last.Kind == EditKind.InsertRun && last.Grew == grew)
            {
                last.Value++;
                _structure[^1] = last;
                return;
            }
        }

        _structure.Add(new StructuralEdit(1, EditKind.InsertRun, grew));
    }

    private void RecordRemove(int denseIndex)
    {
        if (_isRecording)
        {
            _structure.Add(new StructuralEdit(denseIndex, EditKind.Remove, false));
        }
    }

    // Records the first write to a row
    private void Capture(SlotHandle<TTag> handle)
    {
        if (!_isRecording)
        {
            return;
        }

        int sparseIndex = handle.SlotIndex;
        Debug.Assert((uint)sparseIndex < (uint)_touchedCount);
        if (_touched[sparseIndex])
        {
            return;
        }

        T* row = Get(handle);
        Debug.Assert(row is not null);
        _savedRows.Add(new SavedRow(handle, *row));
        _touched[sparseIndex] = true;
    }

    private void CaptureAll()
    {
        if (!_isRecording)
        {
            return;
        }

        for (int denseIndex = 0; denseIndex < Count; denseIndex++)
        {
            Capture(SlotHandle<TTag>.FromSlotIndex(_denseToSparse[denseIndex]));
        }
    }

    private void UndoInsert(bool grew)
    {
        Debug.Assert(!IsEmpty);
        int lastDenseIndex = Count - 1;
        int sparseIndex = _denseToSparse[lastDenseIndex];
        _rows.RemoveLast();
        _denseToSparse[lastDenseIndex] = 0;

        if (grew)
        {
            Debug.Assert(sparseIndex == _slotCount - 1);
            _slotCount--;
            _sparseToDense[_slotCount] = 0;
        }
        else
        {
            _sparseToDense[sparseIndex] = EncodeFree(_freeHead);
            _freeHead = sparseIndex;
        }
    }

    private void UndoRemove(int denseIndex)
    {
        Debug.Assert(_freeHead != FreeListEnd);
        int sparseIndex = _freeHead;
        int freeEntry = _sparseToDense[sparseIndex];
        Debug.Assert(IsFree(freeEntry));
        _freeHead = DecodeFree(freeEntry);

        int denseCount = Count;
        Debug.Assert((uint)denseIndex <= (uint)denseCount);
        if (denseIndex == denseCount)
        {
            _rows.Add();
            _denseToSparse[denseIndex] = sparseIndex;
        }
        else
        {
            T moved = *_rows.Get(denseIndex);
            _rows.Add(moved);

            int movedSparseIndex = _denseToSparse[denseIndex];
            _denseToSparse[denseCount] = movedSparseIndex;
            _sparseToDense[movedSparseIndex] = denseCount;

            *_rows.Get(denseIndex) = default;
            _denseToSparse[denseIndex] = sparseIndex;
        }

        _sparseToDense[sparseIndex] = denseIndex;
    }

    private void EnsureTouchedCapacity(int required)
    {
        if (required <= _touched.Length)
        {
            return;
        }

        int half = _touched.Length / 2;
        int geometric =
            _touched.Length > int.MaxValue - half ? int.MaxValue : _touched.Length + half;
        Array.Resize(ref _touched, Math.Max(required, geometric));
    }

    private void EndRecording()
    {
        if (_touchedCount != 0)
        {
            Array.Clear(_touched, 0, _touchedCount);
        }
        _touchedCount = 0;
        _isRecording = false;
    }

    private static bool IsFree(int entry)
    {
        return entry < 0;
    }

    private static int EncodeFree(int next)
    {
        return unchecked(-next - 2);
    }

    private static int DecodeFree(int entry)
    {
        return unchecked(-entry - 2);
    }

    internal enum EditKind : byte
    {
        InsertRun,
        Remove,
    }

    internal struct StructuralEdit(int value, EditKind kind, bool grew)
    {
        public int Value = value;
        public EditKind Kind = kind;
        public bool Grew = grew;
    }

    internal readonly struct SavedRow(SlotHandle<TTag> handle, T row)
    {
        public SlotHandle<TTag> Handle { get; } = handle;
        public T Row { get; } = row;
    }

    internal sealed class Patch
    {
        private readonly List<StructuralEdit> _structure;
        private readonly List<SavedRow> _savedRows;

        internal Patch(List<StructuralEdit> structure, List<SavedRow> savedRows)
        {
            _structure = structure;
            _savedRows = savedRows;
        }

        public int ByteSize =>
            checked(
                (_structure.Count * Unsafe.SizeOf<StructuralEdit>())
                + (_savedRows.Count * Unsafe.SizeOf<SavedRow>())
            );

        internal List<StructuralEdit> Structure => _structure;
        internal List<SavedRow> SavedRows => _savedRows;
    }
}
