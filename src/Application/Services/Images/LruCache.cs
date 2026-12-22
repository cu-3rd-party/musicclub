namespace CuMusicClub.Application.Services.Images;

/// <summary>
/// Маленький потокобезопасный LRU с бюджетом в байтах.
/// Лок держим только на операциях со словарём — декодирование и кодирование идут снаружи.
/// </summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly long _capacityBytes;
    private readonly Func<TValue, long> _sizeOf;
    private readonly object _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _order = new();
    private long _bytes;

    public LruCache(long capacityBytes, Func<TValue, long> sizeOf)
    {
        _capacityBytes = capacityBytes;
        _sizeOf = sizeOf;
    }

    public int Count
    {
        get
        {
            lock (_gate) return _map.Count;
        }
    }

    public long SizeBytes
    {
        get
        {
            lock (_gate) return _bytes;
        }
    }

    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue(key, out var node))
            {
                value = default!;
                return false;
            }

            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
    }

    public void Set(TKey key, TValue value)
    {
        var size = _sizeOf(value);
        if (size > _capacityBytes) return; // одна запись больше всего кэша — не кэшируем вовсе

        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _map.Remove(key);
                _bytes -= _sizeOf(existing.Value.Value);
            }

            var node = _order.AddFirst(new Entry(key, value));
            _map[key] = node;
            _bytes += size;

            while (_bytes > _capacityBytes && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= _sizeOf(last.Value.Value);
            }
        }
    }

    private sealed record Entry(TKey Key, TValue Value);
}
