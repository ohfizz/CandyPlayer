namespace CandyPlayer.Domain.Playback;

public sealed record QueueEntry(
    Guid TrackId,
    string FilePath,
    string Title,
    string Artist,
    string Album,
    string? ArtworkPath,
    TimeSpan Duration);

public readonly record struct QueueStep(QueueEntry? Entry, int VisibleIndex, bool Ended, bool RestartedCurrent)
{
    public static QueueStep Empty { get; } = new(null, -1, false, false);
    public static QueueStep End { get; } = new(null, -1, true, false);
}

public sealed class QueueManager
{
    private readonly List<QueueEntry> _items = [];
    private readonly List<int> _order = [];
    private readonly List<int> _history = [];
    private readonly Random _random;
    private int _cursor = -1;

    public QueueManager(int? seed = null)
    {
        _random = seed is int value ? new Random(value) : new Random();
    }

    public bool Shuffle { get; private set; }
    public RepeatMode Repeat { get; private set; } = RepeatMode.Off;
    public IReadOnlyList<QueueEntry> Items => _items;
    public int CurrentVisibleIndex => _cursor >= 0 && _cursor < _order.Count ? _order[_cursor] : -1;
    public QueueEntry? Current => CurrentVisibleIndex >= 0 ? _items[CurrentVisibleIndex] : null;

    public IReadOnlyList<QueueEntry> UpNext
    {
        get
        {
            if (_cursor < 0)
                return _order.Select(index => _items[index]).ToArray();

            return _order.Skip(_cursor + 1).Select(index => _items[index]).ToArray();
        }
    }

    public void SetRepeat(RepeatMode mode) => Repeat = mode;

    public void SetShuffle(bool enabled)
    {
        if (Shuffle == enabled)
            return;

        var current = CurrentVisibleIndex;
        Shuffle = enabled;
        RebuildOrder(current);
    }

    public void Replace(IReadOnlyList<QueueEntry> entries, int startIndex)
    {
        _items.Clear();
        _items.AddRange(entries);
        _history.Clear();
        _order.Clear();

        if (_items.Count == 0)
        {
            _cursor = -1;
            return;
        }

        if (startIndex < 0 || startIndex >= _items.Count)
            startIndex = 0;

        if (Shuffle)
        {
            var indices = Enumerable.Range(0, _items.Count).Where(index => index != startIndex).ToList();
            ShuffleList(indices);
            indices.Insert(0, startIndex);
            _order.AddRange(indices);
            _cursor = 0;
        }
        else
        {
            _order.AddRange(Enumerable.Range(0, _items.Count));
            _cursor = startIndex;
        }
    }

    public void Enqueue(IReadOnlyList<QueueEntry> entries)
    {
        foreach (var entry in entries)
        {
            _items.Add(entry);
            var index = _items.Count - 1;
            if (Shuffle && _order.Count > 0 && _cursor >= 0 && _cursor < _order.Count)
            {
                var slot = _cursor + 1;
                var range = _order.Count - slot;
                if (range > 0)
                    slot += _random.Next(range + 1);
                _order.Insert(Math.Clamp(slot, 0, _order.Count), index);
            }
            else
            {
                _order.Add(index);
            }
        }
    }

    public void Clear()
    {
        _items.Clear();
        _order.Clear();
        _history.Clear();
        _cursor = -1;
    }

    public QueueEntry? PlayAt(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= _items.Count)
            return null;

        var orderPos = _order.IndexOf(visibleIndex);
        if (orderPos < 0)
            return null;

        if (_cursor >= 0 && _cursor < _order.Count && _order[_cursor] != visibleIndex)
            PushHistory(_order[_cursor]);

        _cursor = orderPos;
        return Current;
    }

    public bool RemoveAt(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= _items.Count)
            return false;

        var removedOrderPos = _order.IndexOf(visibleIndex);
        var wasCurrent = removedOrderPos == _cursor;
        _items.RemoveAt(visibleIndex);
        RemapCollections(visibleIndex);

        if (_order.Count == 0)
        {
            _cursor = -1;
            return wasCurrent;
        }

        if (removedOrderPos >= 0 && removedOrderPos < _cursor)
            _cursor--;

        if (wasCurrent && _cursor >= _order.Count)
            _cursor = _order.Count - 1;

        if (_cursor >= _order.Count)
            _cursor = _order.Count - 1;

        return wasCurrent;
    }

    public void Move(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= _items.Count || to >= _items.Count)
            return;

        var item = _items[from];
        _items.RemoveAt(from);
        _items.Insert(to, item);

        for (var i = 0; i < _order.Count; i++)
            _order[i] = MapMove(_order[i], from, to);
        for (var i = 0; i < _history.Count; i++)
            _history[i] = MapMove(_history[i], from, to);
    }

    public QueueStep Next(bool naturalCompletion)
    {
        if (_items.Count == 0 || _order.Count == 0)
            return QueueStep.Empty;

        if (Repeat == RepeatMode.Track && naturalCompletion && Current is not null)
            return new QueueStep(Current, CurrentVisibleIndex, false, true);

        if (_cursor < 0)
        {
            _cursor = 0;
            return new QueueStep(Current, CurrentVisibleIndex, false, false);
        }

        PushHistory(_order[_cursor]);

        if (_cursor + 1 < _order.Count)
        {
            _cursor++;
            return new QueueStep(Current, CurrentVisibleIndex, false, false);
        }

        if (Repeat == RepeatMode.Queue)
        {
            if (Shuffle)
            {
                RebuildOrder(-1);
                _cursor = 0;
            }
            else
            {
                _cursor = 0;
            }

            return new QueueStep(Current, CurrentVisibleIndex, false, false);
        }

        return QueueStep.End;
    }

    public QueueStep Previous()
    {
        if (_items.Count == 0)
            return QueueStep.Empty;

        if (_history.Count > 0)
        {
            var visible = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            var orderPos = _order.IndexOf(visible);
            if (orderPos >= 0)
            {
                _cursor = orderPos;
                return new QueueStep(Current, CurrentVisibleIndex, false, false);
            }
        }

        if (_cursor > 0)
        {
            _cursor--;
            return new QueueStep(Current, CurrentVisibleIndex, false, false);
        }

        return Current is null ? QueueStep.Empty : new QueueStep(Current, CurrentVisibleIndex, false, true);
    }

    private void RebuildOrder(int currentVisible)
    {
        _order.Clear();
        if (_items.Count == 0)
        {
            _cursor = -1;
            _history.Clear();
            return;
        }

        if (!Shuffle)
        {
            _order.AddRange(Enumerable.Range(0, _items.Count));
            _cursor = currentVisible >= 0 ? currentVisible : -1;
            return;
        }

        var indices = Enumerable.Range(0, _items.Count).ToList();
        if (currentVisible >= 0)
            indices.Remove(currentVisible);
        ShuffleList(indices);
        if (currentVisible >= 0)
            indices.Insert(0, currentVisible);
        _order.AddRange(indices);
        _cursor = currentVisible >= 0 ? 0 : -1;
    }

    private void RemapCollections(int removed)
    {
        int Map(int index) => index == removed ? -1 : index > removed ? index - 1 : index;

        var order = _order.Select(Map).Where(index => index >= 0).ToList();
        _order.Clear();
        _order.AddRange(order);

        var history = _history.Select(Map).Where(index => index >= 0).ToList();
        _history.Clear();
        _history.AddRange(history);
    }

    private static int MapMove(int index, int from, int to)
    {
        if (index == from)
            return to;
        if (from < to && index > from && index <= to)
            return index - 1;
        if (from > to && index >= to && index < from)
            return index + 1;
        return index;
    }

    private void PushHistory(int visibleIndex)
    {
        if (_history.Count > 0 && _history[^1] == visibleIndex)
            return;
        _history.Add(visibleIndex);
        if (_history.Count > 200)
            _history.RemoveAt(0);
    }

    private void ShuffleList(List<int> values)
    {
        for (var i = values.Count - 1; i > 0; i--)
        {
            var swap = _random.Next(i + 1);
            (values[i], values[swap]) = (values[swap], values[i]);
        }
    }
}
