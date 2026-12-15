namespace DogBrowser.Core.Navigation;

/// <summary>
/// Tracks which pages keep a live web view. A long trail cannot keep one web view
/// per node, so only the most recently used <see cref="Capacity"/> stay alive; the rest
/// keep URL, title, icon and scroll position and reload when opened.
/// </summary>
public sealed class LruPool<TKey>(int capacity) where TKey : notnull
{
    private readonly LinkedList<TKey> _order = new();
    private readonly Dictionary<TKey, LinkedListNode<TKey>> _map = new();
    private readonly HashSet<TKey> _pinned = new();

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public int Count => _map.Count;

    public bool Contains(TKey key) => _map.ContainsKey(key);

    /// <summary>Most recent first.</summary>
    public IEnumerable<TKey> Keys => _order;

    /// <summary>Pinned keys are never evicted (for example a page playing audio).</summary>
    public void SetPinned(TKey key, bool pinned)
    {
        if (pinned) _pinned.Add(key);
        else _pinned.Remove(key);
    }

    /// <summary>Marks a key as used now. Returns the keys that must be released.</summary>
    public IReadOnlyList<TKey> Touch(TKey key)
    {
        if (_map.TryGetValue(key, out var existing))
            _order.Remove(existing);
        _map[key] = _order.AddFirst(key);

        var evicted = new List<TKey>();
        var cursor = _order.Last;
        while (_map.Count > Capacity && cursor is not null)
        {
            var prev = cursor.Previous;
            if (!_pinned.Contains(cursor.Value) && !EqualityComparer<TKey>.Default.Equals(cursor.Value, key))
            {
                _order.Remove(cursor);
                _map.Remove(cursor.Value);
                evicted.Add(cursor.Value);
            }
            cursor = prev;
        }
        return evicted;
    }

    public bool Remove(TKey key)
    {
        _pinned.Remove(key);
        if (!_map.Remove(key, out var node))
            return false;
        _order.Remove(node);
        return true;
    }
}
