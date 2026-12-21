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
}
