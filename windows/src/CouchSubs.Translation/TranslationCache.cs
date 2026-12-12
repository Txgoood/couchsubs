// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics.CodeAnalysis;

namespace CouchSubs.Translation;

/// <summary>Evict a single least recently used entry. Translation and turns share one lifetime.</summary>
internal sealed class TranslationCache<T>(int capacity) where T : class
{
    private readonly object gate = new();
    private readonly LinkedList<string> order = new();
    private readonly Dictionary<string, (T Value, LinkedListNode<string> Node)> entries = new(StringComparer.Ordinal);

    public bool TryGetValue(string key, [NotNullWhen(true)] out T? value)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(key, out var entry))
            {
                value = null;
                return false;
            }
            order.Remove(entry.Node);
            order.AddFirst(entry.Node);
            value = entry.Value;
            return true;
        }
    }

    public void Store(string key, T value)
    {
        lock (gate)
        {
            if (entries.Remove(key, out var previous)) order.Remove(previous.Node);
            entries.Add(key, (value, order.AddFirst(key)));
            if (entries.Count <= capacity) return;
            entries.Remove(order.Last!.Value);
            order.RemoveLast();
        }
    }
}

internal sealed record CachedDialogue(string Text, IReadOnlyList<CouchSubs.Core.Dubbing.SpokenLine> Lines);
