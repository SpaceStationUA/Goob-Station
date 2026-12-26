// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Paper;
using Robust.Shared.Map;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningSystem
{
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    private readonly Dictionary<string, string> _grades = new();
    private readonly HashSet<string> _techDisks = new();
    // Leaving a pod or changing the avatar's shape must not restore the no-hit bonus.
    private readonly HashSet<EntityUid> _injured = new();
    private TimeSpan _runStart;
    private TimeSpan _cooldown;
    private float _servoBonus;

    public IReadOnlyDictionary<string, string> Grades => _grades;

    public static TimeSpan Cooldown(int capacitor) => TimeSpan.FromSeconds(120 - 18 * (capacitor - 1));

    public static int Score(PirateQuantumConsoleDomainState domain, TimeSpan elapsed, int threats)
    {
        var speed = elapsed.TotalSeconds switch
        {
            <= 60 => 10,
            <= 120 => 5,
            <= 300 => 3,
            <= 600 => 2,
            _ => 1,
        };
        return threats * 5 + domain.Reward + speed * (domain.Difficulty + 1);
    }

    public static string Grade(int score) => score switch
    {
        < 5 => "D",
        < 8 => "C",
        < 11 => "B",
        < 14 => "A",
        _ => "S",
    };

    private void RateRun(EntityUid console, bool random, PirateQuantumConsoleDomainState domain,
        PirateBitrunningRewardComponent payout, EntityCoordinates output)
    {
        var elapsed = _timing.CurTime - _runStart;
        var threats = _threats.SpawnedThreats;
        var score = Score(domain, elapsed, threats);
        _threats.AddThreat(score);
        var grade = Grade(score);
        const string ranking = "DCBAS";
        if (!_grades.TryGetValue(domain.Id, out var best) || ranking.IndexOf(grade[0]) > ranking.IndexOf(best[0]))
            _grades[domain.Id] = grade;

        var players = 0;
        var unhurt = 0;
        var sessions = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (sessions.MoveNext(out _, out var session))
        {
            if (session.Console != console || session.Ending || !IsAvailable(session.Avatar))
                continue;

            players++;
            if (domain.Difficulty > 0 && domain.Id != "stairs_and_cliffs" && !_injured.Contains(session.Mind))
                unhurt++;
        }

        payout.Domain = domain.Id;
        payout.Stars = domain.Reward;
        payout.Bonus = 0.8f + (random ? 0.2f : 0) + _servoBonus + 2 * threats
            + Math.Max(players - 1, 0) * 1.1f + unhurt * 0.8f;
        payout.TechDisk = domain.Difficulty >= 2 && grade is "A" or "S" && _techDisks.Add(domain.Id);

        var certificate = SpawnAttachedTo("Paper", output);
        _metaData.SetEntityName(certificate, Loc.GetString("pirate-bitrunner-certificate"));
        _paper.SetContent(certificate, Loc.GetString("pirate-bitrunner-result",
            ("domain", Loc.GetString(domain.Name)), ("grade", grade), ("time", (int) elapsed.TotalSeconds),
            ("threats", threats), ("stars", domain.Reward + (random ? 1 : 0)), ("players", players),
            ("unhurt", unhurt), ("bonus", MathF.Round(payout.Bonus, 1)), ("difficulty", domain.Difficulty),
            ("mode", Loc.GetString(random ? "pirate-bitrunner-mode-random" : "pirate-bitrunner-mode-manual"))));
    }
}
