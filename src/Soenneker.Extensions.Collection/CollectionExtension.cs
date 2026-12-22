using Soenneker.Extensions.List;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Soenneker.Extensions.Collection;

/// <summary>
/// Helpful Collection extension methods
/// </summary>
public static class CollectionExtension
{
    /// <summary>
    /// Removes all elements in the specified sequence from the target collection.
    /// </summary>
    /// <remarks>The operation modifies the collection in place and removes every matching occurrence. List and hash-set targets use
    /// optimized removal paths. Other collection types are enumerated before removal so they are not modified during enumeration.</remarks>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection from which elements will be removed. If null or empty, no action is taken.</param>
    /// <param name="toRemove">The sequence of elements to remove from the collection. If null or empty, no elements are removed.</param>
    /// <param name="comparer">An optional equality comparer. When omitted, a hash-set target's comparer is used; other collections use
    /// <see cref="EqualityComparer{T}.Default"/>.</param>
    public static void RemoveEnumerableFromCollection<T>(this ICollection<T>? collection, IEnumerable<T>? toRemove, IEqualityComparer<T>? comparer = null)
    {
        if (collection is null || collection.Count == 0 || toRemove is null)
            return;

        if (ReferenceEquals(collection, toRemove) && collection is List<T> or HashSet<T>)
        {
            collection.Clear();
            return;
        }

        IEqualityComparer<T> effectiveComparer = comparer ?? (collection as HashSet<T>)?.Comparer ?? EqualityComparer<T>.Default;
        if (toRemove is T[] array)
        {
            if (array.Length == 0)
                return;

            if (collection is HashSet<T> set && set.Comparer.Equals(effectiveComparer))
            {
                foreach (T item in array)
                    set.Remove(item);

                return;
            }

            if (collection is List<T> items && ScanDirectly(items.Count, array.Length, comparer))
            {
                if (!typeof(T).IsValueType && comparer is null)
                    items.RemoveAll(static (item, state) => Array.IndexOf((T[])state!, item) >= 0, array);
                else
                    RemoveFromList(items, array, comparer);
                return;
            }
        }

        if (toRemove is List<T> removals)
        {
            if (removals.Count == 0)
                return;

            if (collection is HashSet<T> target && target.Comparer.Equals(effectiveComparer))
            {
                foreach (T item in removals)
                    target.Remove(item);
                return;
            }

            if (collection is List<T> destination && ScanDirectly(destination.Count, removals.Count, comparer, removals))
            {
                if (!typeof(T).IsValueType && comparer is null)
                    destination.RemoveAll(static (item, state) => ((List<T>)state!).Contains(item), removals);
                else
                    RemoveFromList(destination, CollectionsMarshal.AsSpan(removals), comparer);
                return;
            }
        }

        HashSet<T> removalSet = toRemove is HashSet<T> existing && existing.Comparer.Equals(effectiveComparer)
            ? existing
            : new HashSet<T>(toRemove, effectiveComparer);

        if (removalSet.Count == 0)
            return;

        if (collection is List<T> list)
        {
            Span<T> items = CollectionsMarshal.AsSpan(list);
            int write = 0;
            while (write < items.Length && !removalSet.Contains(items[write]))
                write++;

            for (int i = write + 1; i < items.Length; i++)
            {
                if (!removalSet.Contains(items[i]))
                    items[write++] = items[i];
            }

            if (write < items.Length)
                list.RemoveRange(write, items.Length - write);
            return;
        }

        if (collection is HashSet<T> targetSet)
        {
            if (targetSet.Comparer.Equals(removalSet.Comparer))
                targetSet.ExceptWith(removalSet);
            else
                targetSet.RemoveWhere(removalSet.Contains);

            return;
        }

        List<T>? matches = null;
        foreach (T item in collection)
        {
            if (removalSet.Contains(item))
                (matches ??= []).Add(item);
        }

        if (matches is null)
            return;

        foreach (T item in matches)
            collection.Remove(item);
    }

    // For short removal lists, scanning avoids constructing a set. Integer span searches
    // also stay cheap when the destination has only a few items.
    private static bool ScanDirectly<T>(int count, int removalCount, IEqualityComparer<T>? comparer, List<T>? removals = null)
    {
        if (removalCount <= 4)
            return true;
        if (comparer is not null)
            return false;
        if (typeof(T) == typeof(byte))
            return true;
        if (typeof(T) == typeof(int))
            return removalCount <= 32 || count <= 16;

        // A derived list may override enumeration independently of its backing storage.
        return (typeof(T) == typeof(sbyte) || IsWord<T>()) && (removals is null || removals.GetType() == typeof(List<T>));
    }

    private static bool IsWord<T>() => typeof(T) == typeof(short) || typeof(T) == typeof(ushort) || typeof(T) == typeof(char);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ByteIndex<T>(T item) => typeof(T) == typeof(byte) ? (byte)(object)item! : unchecked((byte)(sbyte)(object)item!);

    private static ushort Word<T>(T item) => typeof(T) == typeof(char) ? (char)(object)item! :
        typeof(T) == typeof(short) ? unchecked((ushort)(short)(object)item!) : (ushort)(object)item!;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int RemoveWords<T>(Span<T> items, ReadOnlySpan<T> removals)
    {
        // Each possible 16-bit value owns a single bit, including negative short values.
        const int wordCount = 65536 / 64;
        ulong[] excluded = ArrayPool<ulong>.Shared.Rent(wordCount);
        try
        {
            Array.Clear(excluded, 0, wordCount);
            foreach (T item in removals)
            {
                ushort value = Word(item);
                excluded[value >> 6] |= 1UL << (value & 63);
            }

            int write = 0;
            foreach (T item in items)
            {
                ushort value = Word(item);
                if ((excluded[value >> 6] & (1UL << (value & 63))) == 0)
                    items[write++] = item;
            }

            return write;
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(excluded);
        }
    }

    private static void RemoveFromList<T>(List<T> list, ReadOnlySpan<T> removals, IEqualityComparer<T>? comparer)
    {
        Span<T> items = CollectionsMarshal.AsSpan(list);
        int write = 0;
        if (IsWord<T>() && comparer is null && removals.Length > 4)
        {
            write = RemoveWords(items, removals);
        }
        else if ((typeof(T) == typeof(byte) || typeof(T) == typeof(sbyte)) && comparer is null && removals.Length > 3)
        {
            Span<byte> excluded = stackalloc byte[256];
            excluded.Clear();
            foreach (T item in removals)
                excluded[ByteIndex(item)] = 1;

            while (write < items.Length && excluded[ByteIndex(items[write])] == 0)
                write++;

            for (int i = write + 1; i < items.Length; i++)
            {
                if (excluded[ByteIndex(items[i])] == 0)
                    items[write++] = items[i];
            }
        }
        else
        {
            if (comparer is null && removals.Length <= 3)
            {
                write = ((ReadOnlySpan<T>)items).IndexOfAny(removals, null);
                if (write < 0)
                    return;
            }
            else
            {
                while (write < items.Length && !removals.Contains(items[write], comparer))
                    write++;
            }

            for (int i = write + 1; i < items.Length; i++)
            {
                if (!removals.Contains(items[i], comparer))
                    items[write++] = items[i];
            }
        }

        if (write < items.Length)
            list.RemoveRange(write, items.Length - write);
    }

    /// <summary>
    /// Removes every supplied item from the collection using the collection's equality semantics.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="collection">The collection to mutate.</param>
    /// <param name="toRemove">The items to remove; absent items are ignored.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RemoveFromCollection<T>(this ICollection<T> collection, params T[] toRemove)
    {
        RemoveEnumerableFromCollection(collection, toRemove);
    }

    /// <summary>
    /// Adds an item to the collection if the item is not null.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to add the item to.</param>
    /// <param name="item">The item to add to the collection if it is not null.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void AddIfNotNull<T>(this ICollection<T> collection, T? item)
    {
        if (item is null)
            return;

        collection.Add(item);
    }
}
