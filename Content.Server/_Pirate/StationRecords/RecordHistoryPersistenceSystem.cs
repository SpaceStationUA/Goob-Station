// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Threading.Tasks;
using Content.Server._Pirate.CriminalRecords;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.StationRecords;
using Content.Server.StationRecords.Systems;
using Content.Shared._Pirate.CriminalRecords;
using Content.Shared._Pirate.StationRecords;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Access.Systems;
using Content.Shared.CriminalRecords;
using Content.Shared.Preferences;
using Content.Shared.StationRecords;
using Robust.Shared.Configuration;

namespace Content.Server._Pirate.StationRecords;
// Only attach an owner after its history loads; an empty history must not erase saved rows.
public sealed record RecordHistoryOwner(int ProfileId);
public sealed class RecordHistoryPersistenceSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IServerDbManager _db = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly RecordLogSystem _logs = default!;
    [Dependency] private readonly StationRecordsSystem _records = default!;
    [Dependency] private readonly CitationAccountArrestSystem _citationArrests = default!;
    [Dependency] private readonly RecordsLockSystem _lock = default!;

    private bool _enabled;
    private int _limit;
    private Task? _saveTask;

    // Loaded citation owners. A deleted record leaves no owner entry, but its saved citations must still be cleared.
    private readonly Dictionary<StationRecordKey, int> _citationOwners = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, CCVars.RecordsHistoryPersistence, value => _enabled = value, true);
        Subs.CVar(_cfg, CCVars.RecordsHistoryLimit, value => _limit = Math.Max(0, value), true);

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawn, after: [typeof(StationRecordsSystem)]);
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEnd);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    public override void Shutdown()
    {
        WaitForSave();
        base.Shutdown();
    }

    private async void OnPlayerSpawn(PlayerSpawnCompleteEvent args)
    {
        if (!_enabled || _lock.IsLocked() || !TryGetRecordKey(args.Mob, out var key))
            return;

        // A random character for the round isn't one of the player's slots, so it has no history.
        if (!TryFindSlot(_preferences.GetPreferences(args.Player.UserId), args.Profile, out var slot))
            return;

        var round = _ticker.RoundId;
        try
        {
            var profileId = await _db.GetCharacterProfileIdAsync(args.Player.UserId, slot);
            if (profileId == null)
                return;

            var history = await _db.GetRecordHistoryAsync(profileId.Value, _limit);
            var citations = await _db.GetRecordCitationsAsync(profileId.Value, _limit);
            if (round != _ticker.RoundId || _lock.IsLocked() || !_records.TryGetRecord<GeneralStationRecord>(key, out _))
                return;

            _records.AddRecordEntry(key, new RecordHistoryOwner(profileId.Value));
            _citationOwners[key] = profileId.Value;
            if (history.Count == 0 && citations.Count == 0)
                return;

            _logs.AddArchived(key, history);
            RestoreCitations(key, citations);
            _records.Synchronize(key);
        }
        catch (Exception e)
        {
            Log.Error($"Failed to restore the records history of {ToPrettyString(args.Mob)}: {e}");
        }
    }

    private void RestoreCitations(StationRecordKey key, List<CriminalRecordCitation> citations)
    {
        if (citations.Count == 0)
            return;

        if (!_records.TryGetRecord<CriminalRecord>(key, out var record))
        {
            record = new CriminalRecord();
            _records.AddRecordEntry(key, record);
        }

        _records.TryGetRecord<RecordLogs>(key, out var logs);
        foreach (var citation in citations)
        {
            citation.Id = record.NextCitationId++;
            // Matching timestamps link citations to their history entries.
            citation.LogEntryId = logs?.Security
                .Find(e => e.Kind == RecordLogKind.Citation && e.Time == citation.IssuedAt)?.Id;
            record.Citations.Add(citation);
        }

        _citationArrests.Refresh(key);
    }

    private void OnRoundEnd(RoundEndTextAppendEvent ev)
    {
        Save();
    }

    // Save again: records still change after the round end, for example a paid citation.
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        Save();
        WaitForSave();
        _citationOwners.Clear();
    }

    private void Save()
    {
        if (!_enabled || _lock.IsLocked())
            return;

        var snapshots = CollectSnapshots();
        var citations = CollectCitations();
        if (snapshots.Count == 0 && citations.Count == 0)
            return;

        var limit = _limit;
        WaitForSave();
        // Off the game thread, so the restart can wait for it to finish.
        _saveTask = Task.Run(async () =>
        {
            try
            {
                await _db.SaveRecordHistoryAsync(snapshots, limit);
                await _db.SaveRecordCitationsAsync(citations, limit);
            }
            catch (Exception e)
            {
                Log.Error($"Failed to save records histories: {e}");
            }
        });
    }
    private List<RecordHistorySnapshot> CollectSnapshots()
    {
        var books = new Dictionary<(int ProfileId, RecordLogBook Book), List<RecordLogEntry>>();

        var query = EntityQueryEnumerator<StationRecordsComponent>();
        while (query.MoveNext(out var station, out var stationRecords))
        {
            foreach (var (id, owner) in _records.GetRecordsOfType<RecordHistoryOwner>(station, stationRecords))
            {
                if (!_records.TryGetRecord<RecordLogs>(new StationRecordKey(id, station), out var logs, stationRecords))
                    logs = new RecordLogs();

                foreach (var book in Enum.GetValues<RecordLogBook>())
                {
                    if (!books.TryGetValue((owner.ProfileId, book), out var entries))
                        books[(owner.ProfileId, book)] = entries = new List<RecordLogEntry>();

                    foreach (var entry in logs.Book(book))
                    {
                        if (entry.Kind == RecordLogKind.Background || entry.RoundOnly || entries.Exists(e => SameEntry(e, entry)))
                            continue;

                        // A copy, so the background save never reads an entry that the game changes.
                        entries.Add(entry with { });
                    }
                }
            }
        }

        var snapshots = new List<RecordHistorySnapshot>(books.Count);
        foreach (var ((profileId, book), entries) in books)
        {
            snapshots.Add(new RecordHistorySnapshot(profileId, book, entries));
        }

        return snapshots;
    }

    private List<RecordCitationSnapshot> CollectCitations()
    {
        var byProfile = new Dictionary<int, List<CriminalRecordCitation>>();

        foreach (var (key, profileId) in _citationOwners)
        {
            // A deleted station is not a deleted record: keep the saved citations.
            if (!TryComp<StationRecordsComponent>(key.OriginStation, out var stationRecords))
                continue;

            if (!byProfile.TryGetValue(profileId, out var citations))
                byProfile[profileId] = citations = new List<CriminalRecordCitation>();

            // A deleted criminal record saves an empty list, which clears its saved citations.
            if (!_records.TryGetRecord<CriminalRecord>(key, out var record, stationRecords))
                continue;

            foreach (var citation in record.Citations)
            {
                if (!citation.RoundOnly && !citations.Exists(c => c.IssuedAt == citation.IssuedAt && c.Reason == citation.Reason))
                    citations.Add(citation with { });
            }
        }

        return byProfile.Select(pair => new RecordCitationSnapshot(pair.Key, pair.Value)).ToList();
    }

    private static bool SameEntry(RecordLogEntry a, RecordLogEntry b)
    {
        return a.Time == b.Time && a.Kind == b.Kind && a.Message == b.Message && a.AuthorName == b.AuthorName;
    }

    private void WaitForSave()
    {
        if (_saveTask == null)
            return;

        try
        {
            _saveTask.GetAwaiter().GetResult();
        }
        finally
        {
            _saveTask = null;
        }
    }

    private bool TryGetRecordKey(EntityUid mob, out StationRecordKey key)
    {
        key = default;
        // The key is on the ID card itself, which usually sits inside the PDA in the ID slot.
        if (!_idCard.TryFindIdCard(mob, out var idCard)
            || !TryComp<StationRecordKeyStorageComponent>(idCard, out var keyStorage)
            || keyStorage.Key is not { } storedKey)
        {
            return false;
        }

        key = storedKey;
        return true;
    }

    private static bool TryFindSlot(PlayerPreferences prefs, HumanoidCharacterProfile profile, out int slot)
    {
        if (prefs.TryIndexOfCharacter(profile, out slot))
            return true;

        foreach (var (index, saved) in prefs.Characters)
        {
            if (!saved.MemberwiseEquals(profile))
                continue;

            slot = index;
            return true;
        }

        return false;
    }
}
