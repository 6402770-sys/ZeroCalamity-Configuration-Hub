using System.Collections;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Changes;

/// <summary>Staged, not yet applied edits. One change per setting; staging the same ref replaces the old one.</summary>
public sealed class PendingChangeSet : IEnumerable<ConfigChange>
{
    private readonly object _lock = new();
    private readonly List<ConfigChange> _changes = [];

    public event EventHandler? Changed;

    public int Count { get { lock (_lock) return _changes.Count; } }

    public void Stage(ConfigChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_lock)
        {
            var i = _changes.FindIndex(c => c.Ref == change.Ref);
            if (i >= 0) _changes[i] = change; else _changes.Add(change);
        }
        Raise();
    }

    public bool Unstage(SettingRef reference)
    {
        bool removed;
        lock (_lock) removed = _changes.RemoveAll(c => c.Ref == reference) > 0;
        if (removed) Raise();
        return removed;
    }

    /// <summary>Removes exactly these change instances (a newer change to the same setting stays staged).</summary>
    public int Remove(IEnumerable<ConfigChange> changes)
    {
        var set = changes.ToList();
        int removed;
        lock (_lock) removed = _changes.RemoveAll(c => set.Any(s => ReferenceEquals(s, c)));
        if (removed > 0) Raise();
        return removed;
    }

    public bool TryGet(SettingRef reference, out ConfigChange? change)
    {
        lock (_lock) change = _changes.FirstOrDefault(c => c.Ref == reference);
        return change is not null;
    }

    public bool Contains(SettingRef reference) => TryGet(reference, out _);

    public void Clear()
    {
        bool had;
        lock (_lock) { had = _changes.Count > 0; _changes.Clear(); }
        if (had) Raise();
    }

    /// <summary>Stable copy in staging order.</summary>
    public IReadOnlyList<ConfigChange> Snapshot()
    {
        lock (_lock) return _changes.ToArray();
    }

    public IEnumerator<ConfigChange> GetEnumerator() => Snapshot().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}
