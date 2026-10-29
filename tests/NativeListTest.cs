using GdUnit4;
using TREditor.Mesh.Storage;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed unsafe class NativeListTest
{
    [TestCase]
    public void StartsEmptyWithReservedCapacity()
    {
        using NativeList<int> list = new(8);

        AssertThat(list.Count).IsEqual(0);
        AssertThat(list.Capacity).IsEqual(8);
        AssertThat(list.IsEmpty).IsTrue();
        AssertThat(list.AsSpan().Length).IsEqual(0);
    }

    [TestCase]
    public void AddGrowsAndPreservesValues()
    {
        using NativeList<int> list = new(1);

        list.Add(10);
        list.Add(20);
        int* defaultItem = list.Add();

        AssertThat(list.Count).IsEqual(3);
        AssertThat(list.Capacity >= 3).IsTrue();
        AssertThat(list.AsSpan()[0]).IsEqual(10);
        AssertThat(list.AsSpan()[1]).IsEqual(20);
        AssertThat(*defaultItem).IsEqual(0);
    }

    [TestCase]
    public void PointerProvidesMutableElementAccess()
    {
        using NativeList<TestRow> list = new();
        list.Add(new TestRow { First = 10, Second = 20 });

        TestRow* row = list.Get(0);
        row->Second = 30;

        AssertThat(list.AsReadOnlySpan()[0].First).IsEqual(10);
        AssertThat(list.AsReadOnlySpan()[0].Second).IsEqual(30);
    }

    [TestCase]
    public void ReserveDoesNotShrinkOrLoseValues()
    {
        using NativeList<int> list = new(2);
        list.Add(10);
        list.Add(20);

        list.Reserve(16);
        list.Reserve(4);

        AssertThat(list.Capacity).IsEqual(16);
        AssertThat(list.Count).IsEqual(2);
        AssertThat(list.AsSpan()[0]).IsEqual(10);
        AssertThat(list.AsSpan()[1]).IsEqual(20);
    }

    [TestCase]
    public void RemoveLastAndClearRetainCapacity()
    {
        using NativeList<int> list = new(4);
        list.Add(10);
        list.Add(20);

        list.RemoveLast();
        AssertThat(list.Count).IsEqual(1);
        AssertThat(list.AsSpan()[0]).IsEqual(10);

        list.Clear();
        AssertThat(list.Count).IsEqual(0);
        AssertThat(list.Capacity).IsEqual(4);
        AssertThat(list.IsEmpty).IsTrue();
    }

    private struct TestRow
    {
        public int First;
        public int Second;
    }
}
