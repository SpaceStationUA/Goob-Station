// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from AdventureTimeSS14/space_station_ADT #1425, 9db63d6362.

using System.Linq;
using Content.Server._Pirate.Revolution;
using Content.Server.Fax;
using Content.Server.StationEvents.Events;
using Content.Shared._Pirate;
using Content.Shared.Fax.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Paper;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent]
public sealed partial class CentComRandomEventComponent : Component
{
    [DataField(required: true)] public List<LocId> Directives = new();
}

[RegisterComponent]
public sealed partial class StationDirectivesComponent : Component
{
    public readonly HashSet<LocId> Issued = new();
}

public sealed class CentComRandomEvent : StationEventSystem<CentComRandomEventComponent>
{
    [Dependency] private readonly FaxSystem _fax = default!;

    protected override void Started(EntityUid uid, CentComRandomEventComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        // The station owns the history, so it resets between shifts.
        var issued = EnsureComp<StationDirectivesComponent>(station.Value).Issued;
        var available = component.Directives.Where(id => !issued.Contains(id)).ToList();
        if (available.Count == 0)
            return;

        var directive = RobustRandom.Pick(available);
        issued.Add(directive);

        var title = Loc.GetString("pirate-centcom-directive-title", ("number", issued.Count));
        var body = Loc.GetString("pirate-centcom-directive-message", ("text", Loc.GetString(directive)));
        ChatSystem.DispatchStationAnnouncement(station.Value, body, title, colorOverride: Color.Gold);

        var date = $"{DateTime.UtcNow:dd.MM}.{PirateStationCalendar.CurrentYear:0000}";
        var document = Loc.GetString("pirate-centcom-directive-paper",
            ("title", title), ("date", date), ("body", body));

        // Pirate has command fax routing instead of ADT's ReceiveStationGoal flag.
        var query = EntityQueryEnumerator<FaxMachineComponent>();
        while (query.MoveNext(out var faxUid, out var fax))
        {
            if (!PirateRevolutionOrdersSystem.IsFaxRecipient(fax.FaxName, Array.Empty<string>()) ||
                StationSystem.GetOwningStation(faxUid) != station.Value)
                continue;

            var printout = new FaxPrintout(document, title, null, null, "paper_stamp-centcom",
                new List<StampDisplayInfo>
                {
                    new()
                    {
                        StampedName = Loc.GetString("stamp-component-stamped-name-centcom"),
                        StampedColor = Color.FromHex("#006600"),
                        StampLargeIcon = "large_stamp-centcom",
                    },
                });
            _fax.Receive(faxUid, printout, null, fax);
        }
    }
}
