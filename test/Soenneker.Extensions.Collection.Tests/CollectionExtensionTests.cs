using Soenneker.Tests.Unit;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace Soenneker.Extensions.Collection.Tests;

public class CollectionExtensionTests : UnitTest
{
    [Test]
    public async System.Threading.Tasks.Task SingleRemovalHandlesAllOccurrencesAndCustomComparers()
    {
        var list = new List<string> { "a", "b", "a", "A" };
        list.RemoveFromCollection("a");
        await Assert.That(string.Join(",", list)).IsEqualTo("b,A");
        list.RemoveEnumerableFromCollection(["a"], System.StringComparer.OrdinalIgnoreCase);
        await Assert.That(string.Join(",", list)).IsEqualTo("b");
    }

    [Test]
    public void ListRemovalsAvoidTemporarySets()
    {
        var removals = new List<string> { "a", "b", "a" };
        var list = new List<string> { "a", "A", "c", "b", "a" };
        var set = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "A", "B", "c" };
        list.RemoveEnumerableFromCollection(removals);
        set.RemoveEnumerableFromCollection(removals);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        list.RemoveEnumerableFromCollection(removals);
        set.RemoveEnumerableFromCollection(removals);
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        if (allocated != 0 || list.Count != 2 || list[0] != "A" || list[1] != "c" || set.Count != 1 || !set.Contains("c"))
            throw new System.InvalidOperationException($"Unexpected removal result or allocation of {allocated} bytes.");
    }

    [Test]
    public void SelfRemovalDoesNotAllocateAnIntermediateSet()
    {
        var list = new List<int>(1000) { 1 };
        list.RemoveEnumerableFromCollection(list);
        for (int i = 0; i < 1000; i++)
            list.Add(i);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        list.RemoveEnumerableFromCollection(list);
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0 || list.Count != 0)
            throw new System.InvalidOperationException($"Self removal retained {list.Count} items and allocated {allocated} bytes.");
    }

    [Test]
    public async System.Threading.Tasks.ValueTask RemoveEnumerable_HonorsComparerAcrossCollectionTypes(CancellationToken cancellationToken)
    {
        var set = new HashSet<string>(System.StringComparer.Ordinal) { "Alpha", "Beta" };
        set.RemoveEnumerableFromCollection(["alpha"], System.StringComparer.OrdinalIgnoreCase);

        var collection = new Collection<string> { "Alpha", "alpha", "Beta" };
        collection.RemoveEnumerableFromCollection(["ALPHA"], System.StringComparer.OrdinalIgnoreCase);

        await Assert.That(set.SetEquals(["Beta"])).IsTrue();
        await Assert.That(collection.Count).IsEqualTo(1);
        await Assert.That(collection[0]).IsEqualTo("Beta");
    }

    [Test]
    public async System.Threading.Tasks.Task Byte_removals_keep_order_and_honor_custom_comparers()
    {
        var list = new List<byte> { 0, 255, 1, 9, 0, 3, 255, 1, 255, 2 };
        list.RemoveEnumerableFromCollection(new byte[] { 0, 9, 2, 255, 0 });
        await Assert.That(string.Join(",", list)).IsEqualTo("1,3,1");

        var parity = EqualityComparer<byte>.Create((x, y) => x % 2 == y % 2, x => x % 2);
        list.RemoveEnumerableFromCollection(new List<byte> { 7, 5, 9, 11 }, parity);
        await Assert.That(list.Count).IsEqualTo(0);
    }

    [Test]
    public async System.Threading.Tasks.Task Integer_removals_preserve_unmatched_items_in_order()
    {
        var list = new List<int> { 99, 4, 4, 5, 2, 8, 5, 1, 7 };
        list.RemoveEnumerableFromCollection(new List<int> { 2, 3, 4, 5, 6 });
        await Assert.That(string.Join(",", list)).IsEqualTo("99,8,1,7");

        list.RemoveEnumerableFromCollection(new HashSet<int> { 8, 7 });
        await Assert.That(string.Join(",", list)).IsEqualTo("99,1");
    }

    [Test]
    public void Removes_signed_and_unsigned_extremes_in_order()
    {
        var numbers = new List<short> { short.MinValue, -1, 0, 1, short.MaxValue, -1, 2 };
        numbers.RemoveEnumerableFromCollection(new short[] { short.MinValue, 0, 1, 7, short.MaxValue });
        if (!System.Linq.Enumerable.SequenceEqual(numbers, new short[] { -1, -1, 2 }))
            throw new System.InvalidOperationException();

        var chars = new List<char> { char.MaxValue, 'b', 'c', char.MinValue, 'b' };
        chars.RemoveEnumerableFromCollection(new List<char> { char.MinValue, 'a', 'c', 'd', char.MaxValue });
        if (!System.Linq.Enumerable.SequenceEqual(chars, "bb"))
            throw new System.InvalidOperationException();
    }
}
