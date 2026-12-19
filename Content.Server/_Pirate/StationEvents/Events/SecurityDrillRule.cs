// SPDX-License-Identifier: MIT
// Adapted from ss14Starlight/space-station-14, 10350b91a8, SecurityDrill.

using System.Linq;
using Content.Server.AlertLevel;
using Content.Server.StationEvents.Events;
using Content.Server.StationRecords.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.StationRecords;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent]
public sealed partial class SecurityDrillRuleComponent : Component
{
    [DataField] public string RequiredAlertLevel = "green";
    [DataField] public float BasicDrillChance = 0.2f;
    [DataField(required: true)] public List<LocId> BasicDrillVariants = new();
    [DataField(required: true)] public List<LocId> QuestioningVariants = new();
}

public sealed class SecurityDrillRule : StationEventSystem<SecurityDrillRuleComponent>
{
    [Dependency] private readonly StationRecordsSystem _records = default!;

    protected override void Started(EntityUid uid, SecurityDrillRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station) || !TryComp<AlertLevelComponent>(station, out var alert))
            return;

        // The selected crew member is a volunteer witness, never a wanted suspect.
        var message = alert.CurrentLevel == component.RequiredAlertLevel
            ? PickDrill(station.Value, component)
            : Loc.GetString("security-drill-event-fail-announcement");
        ChatSystem.DispatchStationAnnouncement(station.Value, message, Loc.GetString("pirate-security-drill-sender"),
            playDefaultSound: false);
    }

    private string PickDrill(EntityUid station, SecurityDrillRuleComponent component)
    {
        if (!RobustRandom.Prob(component.BasicDrillChance))
        {
            var crew = _records.GetRecordsOfType<GeneralStationRecord>(station).ToList();
            if (crew.Count > 0)
            {
                return Loc.GetString("security-drill-questioning",
                    ("target", RobustRandom.Pick(crew).Item2.Name),
                    ("drill", Loc.GetString(RobustRandom.Pick(component.QuestioningVariants))));
            }
        }

        return Loc.GetString("security-drill-basic",
            ("drill", Loc.GetString(RobustRandom.Pick(component.BasicDrillVariants))));
    }
}
