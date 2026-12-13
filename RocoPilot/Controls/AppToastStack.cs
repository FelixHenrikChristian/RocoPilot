namespace RocoPilot.Controls;

/// <summary>
/// 垂直通知堆叠的状态管理：新通知始终插入顶部（索引 0），旧通知顺延往下排，超过上限时移除最底部的旧通知。
/// </summary>
internal sealed class AppToastStack<TItem>
    where TItem : class
{
    private readonly List<TItem> _items = [];

    public AppToastStack(int maxVisibleCount = 5)
    {
        if (maxVisibleCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxVisibleCount), "最大可见通知数必须大于 0。");
        }

        MaxVisibleCount = maxVisibleCount;
    }

    public int MaxVisibleCount { get; }

    public IReadOnlyList<TItem> Items => _items;

    public IReadOnlyList<TItem> Push(TItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        _items.Insert(0, item);
        if (_items.Count <= MaxVisibleCount)
        {
            return Array.Empty<TItem>();
        }

        var overflowCount = _items.Count - MaxVisibleCount;
        var evicted = new List<TItem>(overflowCount);
        for (var i = 0; i < overflowCount; i++)
        {
            var lastIndex = _items.Count - 1;
            evicted.Add(_items[lastIndex]);
            _items.RemoveAt(lastIndex);
        }

        return evicted;
    }

    public bool Remove(TItem item)
    {
        return _items.Remove(item);
    }

    public TItem? RemoveFirst(Func<TItem, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        for (var i = 0; i < _items.Count; i++)
        {
            if (predicate(_items[i]))
            {
                var item = _items[i];
                _items.RemoveAt(i);
                return item;
            }
        }

        return null;
    }

    public IReadOnlyList<TItem> Clear()
    {
        if (_items.Count == 0)
        {
            return Array.Empty<TItem>();
        }

        var snapshot = _items.ToArray();
        _items.Clear();
        return snapshot;
    }
}
