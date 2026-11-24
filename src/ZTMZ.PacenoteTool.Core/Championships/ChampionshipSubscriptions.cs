using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Core.Championships;

internal sealed partial class ChampionshipSubscriptions
{
    private sealed record Subscription(string Seen, string Checked, bool Unread);
    [JsonSerializable(typeof(Dictionary<string, Subscription>), TypeInfoPropertyName = "Subscriptions")]
    private sealed partial class SubscriptionJson : JsonSerializerContext { }
    private readonly ChampionshipRepository _repository;
    private readonly string _file;
    private Dictionary<string, Subscription> _items;
    public event Action Changed;

    public ChampionshipSubscriptions(ChampionshipRepository repository)
    {
        _repository = repository;
        _file = Path.Combine(repository.CacheDirectory, "subscriptions.json");
        try { _items = Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { _items = new(); }
    }

    private Dictionary<string, Subscription> Read() => File.Exists(_file)
        ? JsonSerializer.Deserialize(File.ReadAllText(_file), SubscriptionJson.Default.Subscriptions) ?? new() : new();

    public bool HasUnread => _items.Values.Any(s => s.Unread);
    public bool Contains(string id) => id != null && _items.ContainsKey(id);
    public bool Unread(string id) => id != null && _items.TryGetValue(id, out var s) && s.Unread;

    // Both desktop clients share this file. Merge each change into the latest on-disk state.
    private void Update(Func<Dictionary<string, Subscription>, bool> change)
    {
        using var mutex = new Mutex(false, "ZTMZClub.ChampionshipSubscriptions");
        try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            var items = Read();
            if (change(items))
            {
                Directory.CreateDirectory(_repository.CacheDirectory);
                var temp = _file + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(items, SubscriptionJson.Default.Subscriptions));
                File.Move(temp, _file, true);
            }
            _items = items;
        }
        finally { mutex.ReleaseMutex(); }
        Changed?.Invoke();
    }

    public void Set(string id, string revision, bool subscribe) => Update(items =>
    {
        if (!subscribe) return items.Remove(id);
        return items.TryAdd(id, new(revision, revision, false));
    });

    public void Viewed(string id, string revision, bool offline) => Update(items =>
    {
        if (!items.TryGetValue(id, out var current) || current.Seen == revision ||
            (offline && current.Checked != revision)) return false;
        items[id] = new(revision, revision, false);
        return true;
    });

    public async Task CheckAsync(CancellationToken token)
    {
        Update(_ => false);
        if (_items.Count == 0) return;
        var snapshot = _items;
        var latest = await _repository.LatestRevisionAsync(token);
        var pending = snapshot.Where(pair => pair.Value.Checked != latest).GroupBy(pair => pair.Value.Seen).ToArray();
        if (pending.Length == 0) return;
        var versions = await _repository.ChampionshipVersionsAsync(latest, token);
        foreach (var group in pending)
        {
            var seen = group.Key == latest ? versions : await _repository.ChampionshipVersionsAsync(group.Key, token);
            token.ThrowIfCancellationRequested();
            Update(items =>
            {
                bool changed = false;
                foreach (var (id, original) in group)
                {
                    if (items.GetValueOrDefault(id) != original) continue;
                    var unread = versions.TryGetValue(id, out var version) && version != seen.GetValueOrDefault(id);
                    items[id] = new(original.Seen, latest, unread);
                    changed = true;
                }
                return changed;
            });
        }
    }

    public async Task MonitorAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        try
        {
            do
            {
                try { await CheckAsync(token); }
                catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or
                    JsonException or InvalidOperationException or ArgumentException or InvalidDataException or OperationCanceledException) { }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
