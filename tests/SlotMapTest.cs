using System;
using System.Collections.Generic;
using System.Text;
using GdUnit4;
using TREditor.Mesh.Storage;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed unsafe class SlotMapTest
{
    [TestCase]
    public void StartsEmptyWithInvalidDefaultHandle()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> invalid = default;

        AssertThat(map.Count).IsEqual(0);
        AssertThat(map.SlotCount).IsEqual(0);
        AssertThat(map.IsEmpty).IsTrue();
        AssertThat(invalid.IsValid).IsFalse();
        AssertThat(invalid.Value).IsEqual(ulong.MaxValue);
        AssertThat(map.Contains(invalid)).IsFalse();
        AssertThat(map.Get(invalid) == null).IsTrue();
    }

    [TestCase]
    public void RemovalKeepsRowsDenseAndRepairsMappings()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> first = map.Add(new TestRow(10, 1));
        SlotHandle<TestMapTag> middle = map.Add(new TestRow(20, 2));
        SlotHandle<TestMapTag> last = map.Add(new TestRow(30, 3));

        AssertThat(map.Remove(middle)).IsTrue();

        AssertThat(map.Count).IsEqual(2);
        AssertThat(map.SlotCount).IsEqual(3);
        AssertThat(map.Get(middle) == null).IsTrue();
        AssertThat(map.Get(first)->Value).IsEqual(10);
        AssertThat(map.Get(last)->Value).IsEqual(30);
        AssertThat(map.AsReadOnlySpan()[0].Value).IsEqual(10);
        AssertThat(map.AsReadOnlySpan()[1].Value).IsEqual(30);
        AssertThat(map.HandleAt(1) == last).IsTrue();
    }

    [TestCase]
    public void FreelistReusesHandlesInLifoOrderWithoutGenerations()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> first = map.Add(new TestRow(1, 0));
        SlotHandle<TestMapTag> second = map.Add(new TestRow(2, 0));
        SlotHandle<TestMapTag> third = map.Add(new TestRow(3, 0));
        SlotHandle<TestMapTag> fourth = map.Add(new TestRow(4, 0));

        map.Remove(second);
        map.Remove(fourth);
        SlotHandle<TestMapTag> reusedFourth = map.Add(new TestRow(40, 0));
        SlotHandle<TestMapTag> reusedSecond = map.Add(new TestRow(20, 0));

        AssertThat(reusedFourth == fourth).IsTrue();
        AssertThat(reusedSecond == second).IsTrue();
        AssertThat(map.Get(fourth)->Value).IsEqual(40);
        AssertThat(map.Get(second)->Value).IsEqual(20);
        AssertThat(map.Get(first)->Value).IsEqual(1);
        AssertThat(map.Get(third)->Value).IsEqual(3);
    }

    [TestCase]
    public void MutablePointerIsCapturedByRecording()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> handle = map.Add(new TestRow(1, 10));

        map.BeginRecording();
        map.GetMutable(handle)->Value = 2;
        map.GetMutable(handle)->Other = 20;
        SlotMap<TestMapTag, TestRow>.Patch patch = map.CommitRecording();

        AssertThat(map.Get(handle)->Value).IsEqual(2);
        map.Revert(patch);
        AssertThat(map.Get(handle)->Value).IsEqual(1);
        AssertThat(map.Get(handle)->Other).IsEqual(10);
    }

    [TestCase]
    public void RecordingSavesRepeatedlyWrittenRowOnlyOnce()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> handle = map.Add(new TestRow(1, 10));

        map.BeginRecording();
        for (int value = 2; value < 8; value++)
        {
            map.GetMutable(handle)->Value = value;
        }
        SlotMap<TestMapTag, TestRow>.Patch repeatedPatch = map.CommitRecording();

        map.Revert(repeatedPatch);
        map.BeginRecording();
        map.GetMutable(handle)->Value = 9;
        SlotMap<TestMapTag, TestRow>.Patch singlePatch = map.CommitRecording();

        AssertThat(repeatedPatch.ByteSize).IsEqual(singlePatch.ByteSize);
        map.Revert(singlePatch);
        AssertThat(map.Get(handle)->Value).IsEqual(1);
    }

    [TestCase]
    public void MutableSpanCapturesEveryExistingRow()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> first = map.Add(new TestRow(1, 10));
        SlotHandle<TestMapTag> second = map.Add(new TestRow(2, 20));

        map.BeginRecording();
        Span<TestRow> rows = map.AsSpanMutable();
        rows[0].Value = 100;
        rows[1].Other = 200;
        SlotMap<TestMapTag, TestRow>.Patch patch = map.CommitRecording();

        map.Revert(patch);
        AssertThat(map.Get(first)->Value).IsEqual(1);
        AssertThat(map.Get(first)->Other).IsEqual(10);
        AssertThat(map.Get(second)->Value).IsEqual(2);
        AssertThat(map.Get(second)->Other).IsEqual(20);
    }

    [TestCase]
    public void RollbackRecordingRestoresRowsAndAllocatorState()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> retained = map.Add(new TestRow(1, 10));

        map.BeginRecording();
        SlotHandle<TestMapTag> inserted = map.Add(new TestRow(2, 20));
        map.GetMutable(retained)->Value = 100;
        map.RollbackRecording();

        AssertThat(map.Count).IsEqual(1);
        AssertThat(map.Get(retained)->Value).IsEqual(1);
        AssertThat(map.Contains(inserted)).IsFalse();
        AssertThat(map.Add(new TestRow(3, 30)) == inserted).IsTrue();
    }

    [TestCase]
    public void RecordingHandlesGrownSlotRemovedAndReinserted()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> retained = map.Add(new TestRow(1, 10));

        map.BeginRecording();
        SlotHandle<TestMapTag> grown = map.Add(new TestRow(2, 20));
        map.Add(new TestRow(3, 30));
        map.Remove(grown);
        AssertThat(map.Add(new TestRow(4, 40)) == grown).IsTrue();
        SlotMap<TestMapTag, TestRow>.Patch patch = map.CommitRecording();

        map.Revert(patch);
        AssertThat(map.Count).IsEqual(1);
        AssertThat(map.SlotCount).IsEqual(1);
        AssertThat(map.Get(retained)->Value).IsEqual(1);
        AssertThat(map.Add(new TestRow(5, 50)) == grown).IsTrue();
    }

    [TestCase]
    public void RecordingRestoresAllocatorAndReplaysHandles()
    {
        using SlotMap<TestMapTag, TestRow> map = new();
        SlotHandle<TestMapTag> first = map.Add(new TestRow(10, 1));
        SlotHandle<TestMapTag> second = map.Add(new TestRow(20, 2));
        SlotHandle<TestMapTag> third = map.Add(new TestRow(30, 3));
        SlotHandle<TestMapTag> fourth = map.Add(new TestRow(40, 4));
        map.Remove(second);
        map.Remove(fourth);

        map.BeginRecording();
        SlotHandle<TestMapTag> reusedFourth = map.Add(new TestRow(41, 4));
        SlotHandle<TestMapTag> reusedSecond = map.Add(new TestRow(21, 2));
        SlotHandle<TestMapTag> grown = map.Add(new TestRow(50, 5));
        map.GetMutable(first)->Value = 11;
        map.Remove(reusedFourth);
        SlotHandle<TestMapTag> reusedAgain = map.Add(new TestRow(42, 4));
        SlotMap<TestMapTag, TestRow>.Patch patch = map.CommitRecording();
        string edited = State(map);

        map.Revert(patch);
        AssertThat(State(map)).IsEqual("0:10:1;2:30:3;");
        AssertThat(map.Contains(grown)).IsFalse();

        map.BeginRecording();
        SlotHandle<TestMapTag> replayFourth = map.Add(new TestRow(41, 4));
        SlotHandle<TestMapTag> replaySecond = map.Add(new TestRow(21, 2));
        SlotHandle<TestMapTag> replayGrown = map.Add(new TestRow(50, 5));
        map.GetMutable(first)->Value = 11;
        map.Remove(replayFourth);
        SlotHandle<TestMapTag> replayAgain = map.Add(new TestRow(42, 4));
        map.CommitRecording();

        AssertThat(replayFourth == reusedFourth).IsTrue();
        AssertThat(replaySecond == reusedSecond).IsTrue();
        AssertThat(replayGrown == grown).IsTrue();
        AssertThat(replayAgain == reusedAgain).IsTrue();
        AssertThat(State(map)).IsEqual(edited);
        AssertThat(map.Get(third)->Value).IsEqual(30);
    }

    [TestCase]
    public void RandomizedRecordingRevertsAndReplaysIdentically()
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            using SlotMap<TestMapTag, TestRow> map = new();
            RandomOperations(map, seed, 40);
            string before = State(map);

            map.BeginRecording();
            List<SlotHandle<TestMapTag>> firstHandles = RandomOperations(map, seed * 100, 80);
            SlotMap<TestMapTag, TestRow>.Patch patch = map.CommitRecording();
            string after = State(map);

            map.Revert(patch);
            AssertThat(State(map)).IsEqual(before);

            map.BeginRecording();
            List<SlotHandle<TestMapTag>> replayHandles = RandomOperations(map, seed * 100, 80);
            map.CommitRecording();

            AssertThat(Handles(replayHandles)).IsEqual(Handles(firstHandles));
            AssertThat(State(map)).IsEqual(after);
        }
    }

    private static List<SlotHandle<TestMapTag>> RandomOperations(
        SlotMap<TestMapTag, TestRow> map,
        int seed,
        int steps
    )
    {
        Random random = new(seed);
        List<SlotHandle<TestMapTag>> inserted = [];

        for (int step = 0; step < steps; step++)
        {
            List<SlotHandle<TestMapTag>> live = [];
            for (ulong value = 0; value < (ulong)map.SlotCount; value++)
            {
                SlotHandle<TestMapTag> handle = new(value);
                if (map.Contains(handle))
                {
                    live.Add(handle);
                }
            }

            int choice = random.Next(3);
            if (choice == 0 || live.Count == 0)
            {
                inserted.Add(map.Add(new TestRow(random.Next(), random.Next())));
            }
            else if (choice == 1)
            {
                map.Remove(live[random.Next(live.Count)]);
            }
            else
            {
                map.GetMutable(live[random.Next(live.Count)])->Value = random.Next();
            }
        }

        return inserted;
    }

    private static string State(SlotMap<TestMapTag, TestRow> map)
    {
        StringBuilder result = new();
        for (int denseIndex = 0; denseIndex < map.Count; denseIndex++)
        {
            SlotHandle<TestMapTag> handle = map.HandleAt(denseIndex);
            TestRow* row = map.Get(handle);
            result.Append(handle.Value);
            result.Append(':');
            result.Append(row->Value);
            result.Append(':');
            result.Append(row->Other);
            result.Append(';');
        }
        return result.ToString();
    }

    private static string Handles(List<SlotHandle<TestMapTag>> handles)
    {
        return string.Join(',', handles.ConvertAll(handle => handle.Value.ToString()));
    }

    private readonly struct TestMapTag;

    private struct TestRow(int value, int other)
    {
        public int Value = value;
        public int Other = other;
    }
}
