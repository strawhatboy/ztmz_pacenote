using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace ZTMZ.PacenoteTool.Core.Championships;

public sealed record ChampionshipChoice(string Id, string Name, JsonNode Data)
{
    public override string ToString() => Name;
}
public sealed record ChampionshipCard(ChampionshipChoice Choice, string Name, string Description, string Years, byte[] Image) : INotifyPropertyChanged
{
    public string SeasonSummary => string.Join(" | ", new[] { Years, Description }.Where(s => !string.IsNullOrWhiteSpace(s)));
    internal Action<bool> SaveSubscription { get; init; }
    private bool _subscribed;
    public bool IsSubscribed
    {
        get => _subscribed;
        set
        {
            if (value == _subscribed) return;
            SaveSubscription(value);
            PropertyChanged?.Invoke(this, new(nameof(IsSubscribed)));
        }
    }
    public bool Unread { get; private set; }
    public event PropertyChangedEventHandler PropertyChanged;

    internal void UpdateSubscription(bool subscribed, bool unread)
    {
        if (_subscribed != subscribed)
        {
            _subscribed = subscribed;
            PropertyChanged?.Invoke(this, new(nameof(IsSubscribed)));
        }
        if (Unread != unread)
        {
            Unread = unread;
            PropertyChanged?.Invoke(this, new(nameof(Unread)));
        }
    }
}
public sealed record ChampionshipTableRow(string Rank, string Driver, string Points, IReadOnlyList<string> RoundPoints, string Time, string Gap, string Completed, string Details, string Warning, string Marker);
public sealed record ChampionshipCalendarRow(string Round, string Location, string Dates, string Cars, string Availability);

/// <summary>Shared UI state. Construct and call on the desktop UI thread.</summary>
public sealed class ChampionshipViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly ChampionshipRepository _repository;
    private readonly ChampionshipSubscriptions _subscriptions;
    private string _loadedChampionship;
    private readonly Func<string, string> _text;
    private readonly Action<Uri> _open;
    private CancellationTokenSource _operation;
    private int _generation;
    private bool _setting;
    private bool _initialized;
    private JsonObject _edition;
    private JsonObject _standings;
    private JsonObject _results;
    private JsonObject _preferences = new();
    private string _status = "", _search = "", _myDriver = "", _referenceMessage = "", _updatedAt = "", _emptyMessage = "";
    private bool _isBusy;
    private byte[] _coverBytes;
    private ChampionshipChoice _championship, _year, _phase, _division, _round;
    private IReadOnlyList<ChampionshipChoice> _championships = [], _years = [], _phases = [], _divisions = [], _rounds = [], _references = [];
    private IReadOnlyList<ChampionshipTableRow> _standingsRows = [], _resultRows = [];
    private IReadOnlyList<ChampionshipCalendarRow> _calendarRows = [];
    private ChampionshipTableRow _selectedResult;

    public ChampionshipViewModel(Func<string, string> text, Action<Uri> open, ChampionshipRepository repository = null)
    {
        _text = text; _open = open; _repository = repository ?? new();
        _subscriptions = new(_repository);
        _subscriptions.Changed += () =>
        {
            Notify(nameof(HasUnread));
            foreach (var card in Cards) UpdateCardSubscription(card);
        };
        BackCommand = new ActionCommand(_ => IsDetail = false);
        OpenChampionshipCommand = new ActionCommand(x => {
            if (x is ChampionshipCard card) {
                IsDetail = true;
                if (_subscriptions.Unread(card.Choice.Id))
                    _ = RefreshAsync(card.Choice.Id);
                else if (SelectedChampionship?.Id != card.Choice.Id)
                    SelectedChampionship = card.Choice;
                else if (!IsBusy)
                    MarkViewed();
            }
        });
        RefreshCommand = new ActionCommand(_ => _ = RefreshAsync(), _ => !IsBusy);
        OpenReferenceCommand = new ActionCommand(x => { if (x is ChampionshipChoice c) { try { _open(_repository.GetUri(S(c.Data, "path"))); } catch (Exception) { Status = T("openFailed"); } } });
        try
        {
            var path = Path.Combine(_repository.CacheDirectory, "preferences.json");
            if (File.Exists(path)) _preferences = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new();
            _myDriver = S(_preferences, "myDriver");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or JsonException or InvalidOperationException) { }
    }

    private bool _isDetail;
    public bool IsDetail { get => _isDetail; private set { Set(ref _isDetail, value); Notify(nameof(IsGallery)); } }
    public Task MonitorSubscriptionsAsync(CancellationToken token) => _subscriptions.MonitorAsync(token);
    public bool HasUnread => _subscriptions.HasUnread;
    private void UpdateCardSubscription(ChampionshipCard card) =>
        card.UpdateSubscription(_subscriptions.Contains(card.Choice.Id), _subscriptions.Unread(card.Choice.Id));

    private void SetSubscription(string id, string revision, bool value)
    {
        try { _subscriptions.Set(id, revision, value); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Status = T("subscriptionSaveFailed");
        }
    }
    private void MarkViewed()
    {
        if (!IsDetail || _loadedChampionship != SelectedChampionship?.Id || !_subscriptions.Contains(_loadedChampionship)) return;
        try { _subscriptions.Viewed(_loadedChampionship, _repository.Revision, _repository.IsOffline); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Status = T("subscriptionSaveFailed"); }
    }
    public bool IsGallery => !IsDetail;
    private IReadOnlyList<ChampionshipCard> _cards = [];
    public IReadOnlyList<ChampionshipCard> Cards { get => _cards; private set => Set(ref _cards, value); }
    public ICommand OpenChampionshipCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand OpenReferenceCommand { get; }
    public event PropertyChangedEventHandler PropertyChanged;
    private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null) { field = value; Notify(name); }
    private string T(string key) => _text("championship." + key);
    private static string S(JsonNode n, string key) => n?[key]?.GetValue<string>() ?? "";
    private static JsonArray A(JsonNode n, string key) => n?[key] as JsonArray ?? new();
    private static string Number(JsonNode n) => n == null ? "—" : n.ToJsonString();
    public static string FormatTime(long? milliseconds) => milliseconds is not { } ms ? "—" : $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    private static string Time(JsonNode n) => FormatTime(n?.GetValue<long>());
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string UpdatedAt { get => _updatedAt; private set => Set(ref _updatedAt, value); }
    public string ReferenceMessage { get => _referenceMessage; private set => Set(ref _referenceMessage, value); }
    public string ResultsCoordinator => S(_edition, "resultsCoordinator");
    public bool HasResultsCoordinator => !string.IsNullOrWhiteSpace(ResultsCoordinator);
    public string EmptyMessage { get => _emptyMessage; private set => Set(ref _emptyMessage, value); }
    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); ((ActionCommand)RefreshCommand).Changed(); } }
    public byte[] CoverBytes { get => _coverBytes; private set => Set(ref _coverBytes, value); }
    public double CoverHeightFraction { get; private set; } = 1;
    public string Search { get => _search; set { Set(ref _search, value ?? ""); RebuildTables(); } }
    public string MyDriver { get => _myDriver; set { Set(ref _myDriver, value ?? ""); SavePreferences(); RebuildTables(); } }
    public ChampionshipTableRow SelectedResult { get => _selectedResult; set { Set(ref _selectedResult, value); Notify(nameof(StageDetails)); } }
    public string StageDetails => SelectedResult?.Details ?? T("selectDriver");
    public string StandingsMessage => _standings == null ? T("unavailable") : StandingsRows.Count == 0 ? T("noMatches") : "";
    public IReadOnlyList<ChampionshipChoice> Championships { get => _championships; private set => Set(ref _championships, value); }
    public IReadOnlyList<ChampionshipChoice> Years { get => _years; private set => Set(ref _years, value); }
    public IReadOnlyList<ChampionshipChoice> Phases { get => _phases; private set => Set(ref _phases, value); }
    public IReadOnlyList<ChampionshipChoice> Divisions { get => _divisions; private set => Set(ref _divisions, value); }
    public IReadOnlyList<string> RoundHeaders => Rounds.Select(r => r.Name).ToArray();

    private static int RoundNumber(JsonNode round, int index) =>
        round["number"]?.GetValue<int>() is > 0 and var number ? number : index + 1;
    public IReadOnlyList<ChampionshipChoice> Rounds { get => _rounds; private set { Set(ref _rounds, value); Notify(nameof(RoundHeaders)); } }
    public IReadOnlyList<ChampionshipChoice> References { get => _references; private set => Set(ref _references, value); }
    public IReadOnlyList<ChampionshipTableRow> StandingsRows { get => _standingsRows; private set => Set(ref _standingsRows, value); }
    public IReadOnlyList<ChampionshipTableRow> ResultRows { get => _resultRows; private set => Set(ref _resultRows, value); }
    public IReadOnlyList<ChampionshipCalendarRow> CalendarRows { get => _calendarRows; private set => Set(ref _calendarRows, value); }

    public ChampionshipChoice SelectedChampionship { get => _championship; set { Set(ref _championship, value); if (!_setting) _ = RunAsync(LoadChampionshipAsync); } }
    public ChampionshipChoice SelectedYear { get => _year; set { Set(ref _year, value); if (!_setting) _ = RunAsync(LoadEditionAsync); } }
    public ChampionshipChoice SelectedPhase { get => _phase; set { Set(ref _phase, value); if (!_setting) _ = RunAsync(LoadPhaseAsync); } }
    public ChampionshipChoice SelectedDivision { get => _division; set { Set(ref _division, value); if (!_setting) { SavePreferences(); RebuildTables(); RebuildCalendar(); } } }
    public ChampionshipChoice SelectedRound { get => _round; set { Set(ref _round, value); if (!_setting) _ = RunAsync(LoadResultsAsync); } }
    private void Assign(Action change) { _setting = true; try { change(); } finally { _setting = false; } }
    private ChampionshipChoice Pick(IReadOnlyList<ChampionshipChoice> values, string key) => values.FirstOrDefault(x => x.Id == S(_preferences, key)) ?? values.FirstOrDefault();
    private static IReadOnlyList<ChampionshipChoice> Choices(JsonArray array) => array.Select(n => new ChampionshipChoice(S(n, "id"), S(n, "name"), n)).ToArray();
    public Task EnsureLoadedAsync() => _initialized ? Task.CompletedTask : RefreshAsync();
    public Task RefreshAsync() => RefreshAsync(null);
    private Task RefreshAsync(string preferredId) => RunAsync(async ct =>
    {
        async Task Apply(JsonObject catalog)
        {
            ct.ThrowIfCancellationRequested();
            Assign(() =>
            {
                Championships = Choices(A(catalog, "championships"));
                SelectedChampionship = preferredId == null
                    ? Pick(Championships, "championship")
                    : Championships.FirstOrDefault(c => c.Id == preferredId);
            });
            var revision = _repository.Revision;
            var cards = new List<ChampionshipCard>();
            foreach (var choice in Championships) {
                byte[] image = null;
                if (choice.Data["cover"] is JsonObject cover) {
                    try { image = await _repository.ReadAssetAsync(S(cover, "path"), S(cover, "sha256"), ct); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or System.Net.Http.HttpRequestException or ArgumentException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
                }
                cards.Add(new ChampionshipCard(choice, choice.Name, S(choice.Data, "description"), string.Join(", ", A(choice.Data, "years").Select(x => x?.GetValue<string>())), image)
                {
                    SaveSubscription = value => SetSubscription(choice.Id, revision, value)
                });
            }
            ct.ThrowIfCancellationRequested();
            foreach (var card in cards) UpdateCardSubscription(card);
            Cards = cards;
            await LoadChampionshipAsync(ct);
        }
        try
        {
            await Apply(await _repository.OpenAsync(ct));
            await _repository.ConfirmSnapshotAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is InvalidDataException or IOException or System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            await Apply(await _repository.OpenCachedAsync(ct));
        }
        _initialized = true;
    });

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        _operation?.Cancel();
        var cts = new CancellationTokenSource(); _operation = cts;
        var generation = ++_generation; IsBusy = true; Status = T("loading");
        try
        {
            await work(cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            Status = _repository.IsOffline ? T("offline") : "";
            UpdatedAt = _repository.LastChecked?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "—";
            SavePreferences();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException or System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or FormatException or OperationCanceledException or ArgumentException)
        {
            if (generation == _generation) Status = T("loadFailed");
        }
        finally { if (generation == _generation) IsBusy = false; cts.Dispose(); if (ReferenceEquals(_operation, cts)) _operation = null; }
    }

    private async Task LoadChampionshipAsync(CancellationToken ct)
    {
        _loadedChampionship = null;
        ClearEdition(); Assign(() => { Years = []; SelectedYear = null; }); CoverBytes = null;
        if (SelectedChampionship == null) return;
        var data = await _repository.ReadAsync(S(SelectedChampionship.Data, "path"), "championship", ct); ct.ThrowIfCancellationRequested();
        Assign(() => { Years = Choices(A(data, "editions")); SelectedYear = Pick(Years, "year"); });
        await LoadEditionAsync(ct);
        ct.ThrowIfCancellationRequested();
        _loadedChampionship = SelectedChampionship.Id;
        MarkViewed();
    }

    private void ClearEdition()
    {
        _edition = null; _standings = null; _results = null;
        Notify(nameof(ResultsCoordinator));
        Notify(nameof(HasResultsCoordinator));
        Assign(() => { Phases = []; Divisions = []; Rounds = []; SelectedPhase = null; SelectedDivision = null; SelectedRound = null; });
        References = []; ReferenceMessage = ""; CalendarRows = []; StandingsRows = []; ResultRows = []; SelectedResult = null; EmptyMessage = ""; CoverBytes = null;
    }
    private async Task LoadEditionAsync(CancellationToken ct)
    {
        ClearEdition(); if (SelectedYear == null) return;
        var edition = await _repository.ReadAsync(S(SelectedYear.Data, "path"), "edition", ct); ct.ThrowIfCancellationRequested();
        if (S(edition,"id") != SelectedYear.Id || S(edition,"championshipId") != SelectedChampionship.Id) throw new InvalidDataException("Edition ownership mismatch.");
        _edition = edition;
        Notify(nameof(ResultsCoordinator));
        Notify(nameof(HasResultsCoordinator));
        Assign(() => { Phases = Choices(A(edition, "phases")); SelectedPhase = Pick(Phases, "phase"); });
        await LoadPhaseAsync(ct);
        if (!string.IsNullOrEmpty(S(edition, "referencesPath")))
        {
            try
            {
                var refs = await _repository.ReadAsync(S(edition, "referencesPath"), "references", ct); ct.ThrowIfCancellationRequested();
                References = A(refs, "items").Select(x => new ChampionshipChoice(S(x,"path"), S(x,"file"), x)).ToArray();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is InvalidDataException or UnauthorizedAccessException or IOException or System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException) { ReferenceMessage = T("referencesUnavailable"); }
        }
        // Optional art never prevents the standings from displaying.
        if (edition["cover"] is JsonObject cover)
        {
            try { var bytes = await _repository.ReadAssetAsync(S(cover,"path"), S(cover,"sha256"), ct); ct.ThrowIfCancellationRequested(); CoverHeightFraction = Math.Clamp(cover["topHeightFraction"]?.GetValue<double>() ?? 1, 0.01, 1); CoverBytes = bytes; }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is InvalidDataException or UnauthorizedAccessException or IOException or System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException) { }
        }
    }

    private async Task LoadPhaseAsync(CancellationToken ct)
    {
        _standings = null; _results = null; StandingsRows = []; ResultRows = []; SelectedResult = null;
        Assign(() =>
        {
            var ids = A(SelectedPhase?.Data, "divisions").Select(x => x.GetValue<string>()).ToHashSet();
            Divisions = Choices(new JsonArray(A(_edition, "divisions").Where(x => ids.Contains(S(x,"id"))).Select(x => x.DeepClone()).ToArray()));
            SelectedDivision = Pick(Divisions, "division");
            Rounds = A(SelectedPhase?.Data, "rounds").Select((round, index) => new ChampionshipChoice(
                S(round, "id"), string.Format(CultureInfo.CurrentCulture, T("roundHeader"),
                    RoundNumber(round, index), S(round, "location")), round)).ToArray();
            SelectedRound = Pick(Rounds, "round");
        });
        RebuildCalendar();
        var path = S(SelectedPhase?.Data, "standingsPath");
        if (path.Length > 0) { var d = await _repository.ReadAsync(path, "standings", ct); ct.ThrowIfCancellationRequested(); CheckOwnership(d); _standings = d; }
        await LoadResultsAsync(ct);
    }

    private void CheckOwnership(JsonObject d)
    {
        if (S(d,"championshipId") != SelectedChampionship?.Id || S(d,"editionId") != SelectedYear?.Id || S(d,"phaseId") != SelectedPhase?.Id)
            throw new InvalidDataException("Result ownership mismatch.");
    }
    private async Task LoadResultsAsync(CancellationToken ct)
    {
        _results = null; ResultRows = []; SelectedResult = null;
        var path = S(SelectedRound?.Data, "resultsPath");
        EmptyMessage = path.Length == 0 ? T("unavailable") : "";
        RebuildTables();
        if (path.Length == 0) return;
        var data = await _repository.ReadAsync(path, "round", ct); ct.ThrowIfCancellationRequested(); CheckOwnership(data);
        if (S(data,"roundId") != SelectedRound?.Id) throw new InvalidDataException("Round mismatch.");
        _results = data; RebuildTables();
    }

    private void RebuildCalendar()
    {
        CalendarRows = Rounds.Select(r => new ChampionshipCalendarRow(Number(r.Data["number"]), S(r.Data,"location"), S(r.Data,"startDate") + " — " + S(r.Data,"endDate"),
            SelectedDivision == null ? "—" : S(r.Data["carClasses"],SelectedDivision.Id), S(r.Data,"dataStatus") == "unavailable" ? T("unavailable") : T("imported"))).ToArray();
    }
    private void RebuildTables()
    {
        StandingsRows = Rows(_standings, false); ResultRows = Rows(_results, true);
        if (_results != null) EmptyMessage = ResultRows.Count == 0 ? T("noMatches") : "";
        Notify(nameof(StandingsMessage));
        if (SelectedResult != null && !ResultRows.Contains(SelectedResult)) SelectedResult = null;
    }
    private IReadOnlyList<ChampionshipTableRow> Rows(JsonObject data, bool results)
    {
        var group = A(data,"divisions").FirstOrDefault(x => S(x,"id") == SelectedDivision?.Id);
        return A(group,results ? "results" : "entries").Where(x => S(x,"driverId").Contains(Search, StringComparison.OrdinalIgnoreCase)).Select(x =>
        {
            var driver = S(x,"driverId");
            var warnings = A(x,"warnings").Select(w => w.GetValue<string>() switch
            {
                "duplicate-driver-in-source" => T("duplicate"),
                "published-total-differs-from-round-points" => T("totalMismatch"),
                _ => T("sourceWarning")
            }).ToList();
            if (x["rank"] == null) warnings.Add(T("unclassified"));
            var details = results ? string.Join("\n", A(x,"stageTimesMs").Select((time,i) => $"{A(group,"stageIds")[i]?.GetValue<string>()}:  {Time(time)}")) : "";
            var points = A(x, "roundPoints");
            var roundPoints = results ? Array.Empty<string>() : Rounds.Select((r, i) => RoundNumber(r.Data, i) - 1)
                .Select(i => i < points.Count ? Number(points[i]) : "—").ToArray();
            return new ChampionshipTableRow(Number(x["rank"]),driver,Number(x[results ? "points" : "totalPoints"]),roundPoints,Time(x["totalTimeMs"]),Time(x["gapMs"]),Number(x["completedStages"]),details,string.Join("; ",warnings),driver.Equals(MyDriver,StringComparison.OrdinalIgnoreCase) ? "★" : "");
        }).ToArray();
    }

    private void SavePreferences()
    {
        if (_setting) return;
        foreach (var pair in new[] { ("championship",SelectedChampionship), ("year",SelectedYear), ("phase",SelectedPhase), ("division",SelectedDivision), ("round",SelectedRound) })
            if (pair.Item2 != null) _preferences[pair.Item1] = pair.Item2.Id;
        _preferences["myDriver"] = MyDriver;
        try { Directory.CreateDirectory(_repository.CacheDirectory); File.WriteAllText(Path.Combine(_repository.CacheDirectory,"preferences.json"),_preferences.ToJsonString()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public void Dispose() { _initialized = false; _operation?.Cancel(); }
    private sealed class ActionCommand(Action<object> action, Predicate<object> canExecute = null) : ICommand
    {
        public event EventHandler CanExecuteChanged;
        public bool CanExecute(object parameter) => canExecute?.Invoke(parameter) ?? true;
        public void Execute(object parameter) => action(parameter);
        public void Changed() => CanExecuteChanged?.Invoke(this,EventArgs.Empty);
    }
}
