using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;

[Flags]
public enum SelectionMode
{
    Object = 1 << 0,
    Vertex = 1 << 1,
    Edge = 1 << 2,
    Face = 1 << 3,
}

// ComponentIds is empty for an object selection and populated for a component selection.
public sealed class MeshSelectionGroup : IEquatable<MeshSelectionGroup>
{
    public Guid MeshId { get; }

    public ImmutableArray<ulong> ComponentIds { get; }

    public int Count => ComponentIds.Length;

    public MeshSelectionGroup(Guid meshId)
    {
        MeshId = meshId;
        ComponentIds = [];
    }

    public MeshSelectionGroup(Guid meshId, IEnumerable<ulong> componentIds)
    {
        ArgumentNullException.ThrowIfNull(componentIds);
        MeshId = meshId;
        ComponentIds = [.. componentIds];
        AssertUnique(ComponentIds);
    }

    public bool Equals(MeshSelectionGroup? other)
    {
        if (other is null || MeshId != other.MeshId || Count != other.Count)
        {
            return false;
        }

        for (int index = 0; index < Count; index++)
        {
            if (ComponentIds[index] != other.ComponentIds[index])
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj)
    {
        return obj is MeshSelectionGroup other && Equals(other);
    }

    // While we provide this to satisfy IEquatable, it's not recommended to use
    // for performance reasons
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(MeshId);
        foreach (ulong componentId in ComponentIds)
        {
            hash.Add(componentId);
        }

        return hash.ToHashCode();
    }

    // Selection-building code is responsible for producing canonical component sets.
    [Conditional("DEBUG")]
    private static void AssertUnique(ImmutableArray<ulong> componentIds)
    {
        HashSet<ulong> seen = [];
        foreach (ulong componentId in componentIds)
        {
            Debug.Assert(seen.Add(componentId), "Component IDs must be unique.");
        }
    }
}

// Holds transient selection state for an editing session.
public sealed class SelectionState
{
    public event Action? Changed;

    public SelectionMode Mode { get; private set; } = SelectionMode.Object;

    public ImmutableArray<MeshSelectionGroup> MeshSelections { get; private set; } = [];

    public int Count
    {
        get
        {
            if (Mode == SelectionMode.Object)
            {
                return MeshSelections.Length;
            }

            int count = 0;
            foreach (MeshSelectionGroup selection in MeshSelections)
            {
                count += selection.Count;
            }

            return count;
        }
    }

    public bool IsEmpty => Count == 0;

    internal Snapshot Capture()
    {
        return new Snapshot(Mode, MeshSelections);
    }

    internal void Apply(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Matches(this))
        {
            return;
        }

        Mode = snapshot.Mode;
        MeshSelections = snapshot.MeshSelections;
        Changed?.Invoke();
    }

    internal sealed class Snapshot
    {
        public SelectionMode Mode { get; }

        public ImmutableArray<MeshSelectionGroup> MeshSelections { get; }

        public Snapshot(SelectionMode mode, IEnumerable<MeshSelectionGroup> meshSelections)
            : this(mode, Materialize(meshSelections)) { }

        internal Snapshot(SelectionMode mode, ImmutableArray<MeshSelectionGroup> meshSelections)
        {
            ValidateMode(mode);
            ValidateSelections(mode, meshSelections);
            AssertUniqueMeshes(meshSelections);

            Mode = mode;
            MeshSelections = meshSelections;
        }

        public static Snapshot Empty(SelectionMode mode)
        {
            return new Snapshot(mode, []);
        }

        internal bool Matches(SelectionState state)
        {
            return Mode == state.Mode && GroupsEqual(MeshSelections, state.MeshSelections);
        }

        private static ImmutableArray<MeshSelectionGroup> Materialize(
            IEnumerable<MeshSelectionGroup> meshSelections
        )
        {
            ArgumentNullException.ThrowIfNull(meshSelections);
            return [.. meshSelections];
        }

        private static void ValidateSelections(
            SelectionMode mode,
            ImmutableArray<MeshSelectionGroup> meshSelections
        )
        {
            foreach (MeshSelectionGroup selection in meshSelections)
            {
                ArgumentNullException.ThrowIfNull(selection);
                if (mode == SelectionMode.Object && selection.Count != 0)
                {
                    throw new ArgumentException(
                        "Object selection cannot contain component IDs.",
                        nameof(meshSelections)
                    );
                }

                if (mode != SelectionMode.Object && selection.Count == 0)
                {
                    throw new ArgumentException(
                        "Component selection must contain at least one component ID.",
                        nameof(meshSelections)
                    );
                }
            }
        }

        // Selection-building code is responsible for emitting at most one group per mesh.
        [Conditional("DEBUG")]
        private static void AssertUniqueMeshes(ImmutableArray<MeshSelectionGroup> meshSelections)
        {
            HashSet<Guid> meshIds = [];
            foreach (MeshSelectionGroup selection in meshSelections)
            {
                Debug.Assert(
                    meshIds.Add(selection.MeshId),
                    "Each mesh may appear in at most one selection group."
                );
            }
        }

        private static bool GroupsEqual(
            ImmutableArray<MeshSelectionGroup> left,
            ImmutableArray<MeshSelectionGroup> right
        )
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int index = 0; index < left.Length; index++)
            {
                if (!left[index].Equals(right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        private static void ValidateMode(SelectionMode mode)
        {
            if (
                mode
                is not (
                    SelectionMode.Object
                    or SelectionMode.Vertex
                    or SelectionMode.Edge
                    or SelectionMode.Face
                )
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mode),
                    mode,
                    "Invalid selection mode."
                );
            }
        }
    }
}
