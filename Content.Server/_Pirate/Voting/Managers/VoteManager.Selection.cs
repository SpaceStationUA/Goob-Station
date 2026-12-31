// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Voting;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Voting;
using Robust.Shared.Random;

namespace Content.Server.Voting.Managers;

public sealed partial class VoteManager
{
    private readonly HashSet<int> _pirateSelectionVotes = new();

    private void ApplyVotedPreset(string picked)
    {
        var ticker = _entityManager.System<GameTicker>();
        var previous = ticker.Preset;
        ticker.SetGamePreset(picked);
        if (ticker.Preset?.ID == picked)
            ticker.ExtendLobbyForVotedPreset();

        if (ticker.RunLevel != GameRunLevel.PreRoundLobby || ticker.Preset?.ID != picked ||
            (ticker.Preset.ArenaFallbackMap == null && previous?.ArenaFallbackMap == null))
            return;

        // The lobby starts its station and mode ballots together. Replace any map ballot,
        // including a runoff, and give the winning mode a full map vote before preload.
        foreach (var id in _pirateSelectionVotes.ToArray())
        {
            if (_votes[id].Entries[0].Data is GameMapPrototype)
                _voteHandles[id].Cancel();
        }

        CreateStandardVote(null, StandardVoteType.Map);
    }

    private bool TrySelectVotedMap(GameTicker ticker, GameMapPrototype map)
    {
        if (ticker.Preset?.ArenaFallbackMap == null)
            return _gameMapManager.TrySelectMapIfEligible(map.ID);

        // The list includes the arena fallback when the entire pool is on cooldown.
        if (!_gameMapManager.CurrentlyEligibleMaps().Contains(map))
            return false;

        _gameMapManager.SelectMap(map.ID);
        // A station pinned before the arena was chosen would otherwise mask the vote at preload.
        if (_gameMapManager.GetSelectedMap() is { } configured && !ticker.IsMapEligible(configured))
            _cfg.SetCVar(CCVars.GameMap, string.Empty);

        return true;
    }

    public TimeSpan PirateSelectionTimeLeft => _pirateSelectionVotes
        .Where(id => _votes.TryGetValue(id, out var vote) && !vote.Finished)
        .Select(id => _votes[id].EndTime - _timing.RealTime)
        .DefaultIfEmpty(TimeSpan.Zero)
        .Max();

    public void CancelPirateSelectionVotes()
    {
        foreach (var id in _pirateSelectionVotes.ToArray())
        {
            if (_voteHandles.TryGetValue(id, out var vote))
                vote.Cancel();
        }
        _pirateSelectionVotes.Clear();
    }

    private static int GetPirateEffectiveVotes(VoteEntry entry)
    {
        return PirateVoteRules.EffectiveVotes(entry.Votes, entry.PiratePenalty);
    }

    private void CreatePirateSelectionVote(VoteOptions options, VoteFinishedEventHandler onFinished, bool final = false)
    {
        if (options.Options.Count == 0)
            return;

        var vote = CreateVote(options);
        _pirateSelectionVotes.Add(vote.Id);
        vote.OnCancelled += handle => _pirateSelectionVotes.Remove(handle.Id);
        vote.OnFinished += (handle, args) =>
        {
            _pirateSelectionVotes.Remove(handle.Id);
            var finalistCount = _entityManager.System<PirateVotingSystem>().Configuration.FinalistCount;
            if (!final && finalistCount > 1)
            {
                var ranked = handle.VotesPerOption.Select(pair => (Option: pair.Key, Votes: pair.Value)).ToList();
                _random.Shuffle(ranked);
                var finalists = PirateVoteRules.SelectFinalists(ranked, finalistCount);
                if (finalists.Length > 1 && finalists.Length < options.Options.Count)
                {
                    var runoff = new VoteOptions
                    {
                        Title = options.Title,
                        Duration = options.Duration,
                        InitiatorText = options.InitiatorText,
                        // Do not extend the player's call timeout for the automatic ballot.
                        VoterEligibility = options.VoterEligibility,
                        DisplayVotes = options.DisplayVotes,
                    };
                    foreach (var finalist in finalists)
                    {
                        runoff.Options.Add(options.Options.First(option => Equals(option.data, finalist)));
                        if (options.OptionVisuals.TryGetValue(finalist, out var visual))
                            runoff.OptionVisuals[finalist] = visual;
                        if (options.PiratePenalties.TryGetValue(finalist, out var penalty))
                            runoff.PiratePenalties[finalist] = penalty;
                    }

                    CreatePirateSelectionVote(runoff, onFinished, true);
                    return;
                }
            }

            onFinished(handle, args);
        };
    }

    private void AddPiratePresetPenalties(VoteOptions options)
    {
        var system = _entityManager.System<PirateVotingSystem>();
        foreach (var (_, data) in options.Options)
        {
            if (data is string preset)
                options.PiratePenalties[data] = system.GetPenalty(preset);
        }
    }
}
