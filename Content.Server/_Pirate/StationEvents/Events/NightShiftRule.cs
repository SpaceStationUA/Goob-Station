// SPDX-License-Identifier: MIT
// Event-driven subset of ss14Starlight/space-station-14 #7036.
using Content.Server.AlertLevel;
using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;
using Content.Server.StationEvents.Events;
using Content.Shared.Access.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Station.Components;
using Content.Shared.Verbs;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(NightShiftRule))]
public sealed partial class NightShiftRuleComponent : Component
{
    public EntityUid? Station;
    public bool Night;
    public TimeSpan NextRefresh;
    public readonly HashSet<ApcComponent> DayOverrides = new();
    public readonly HashSet<EntityUid> Dimmed = new();
}

public sealed class NightShiftRule : StationEventSystem<NightShiftRuleComponent>
{
    [Dependency] private readonly SharedPoweredLightSystem _lights = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AlertLevelChangedEvent>(OnAlertChanged);
        // Malf AI already handles the generic Verb event for APCs.
        SubscribeLocalEvent<ApcComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
    }

    protected override void Started(EntityUid uid, NightShiftRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station) || !TryComp<AlertLevelComponent>(station, out var alert))
            return;

        component.Station = station;
        SetNight(component, alert.CurrentLevel is "green" or "blue", "pirate-nightshift-start");
    }

    protected override void Ended(EntityUid uid, NightShiftRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        SetNight(component, false, "pirate-nightshift-end");
        component.Station = null;
        component.DayOverrides.Clear();
        base.Ended(uid, component, gameRule, args);
    }

    private void OnAlertChanged(AlertLevelChangedEvent args)
    {
        var query = EntityQueryEnumerator<NightShiftRuleComponent>();
        while (query.MoveNext(out _, out var shift))
        {
            if (shift.Station == args.Station)
            {
                var night = args.AlertLevel is "green" or "blue";
                SetNight(shift, night, night ? "pirate-nightshift-resume" : "pirate-nightshift-emergency");
            }
        }
    }

    private void SetNight(NightShiftRuleComponent shift, bool night, string message)
    {
        if (shift.Night == night || shift.Station is not { } station)
            return;

        shift.Night = night;
        if (night)
            Refresh(shift);
        else
        {
            foreach (var uid in shift.Dimmed)
            {
                if (!TerminatingOrDeleted(uid) && TryComp<PoweredLightComponent>(uid, out var light))
                    _lights.SetNightLighting((uid, light), false);
            }

            shift.Dimmed.Clear();
        }

        if (!TerminatingOrDeleted(station))
            ChatSystem.DispatchStationAnnouncement(station, Loc.GetString(message), Loc.GetString("pirate-nightshift-sender"));
    }

    private void OnVerbs(Entity<ApcComponent> apc, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !_access.IsAllowed(args.User, apc.Owner))
            return;

        var user = args.User;
        var station = StationSystem.GetOwningStation(apc.Owner);
        var query = EntityQueryEnumerator<NightShiftRuleComponent>();
        while (query.MoveNext(out _, out var shift))
        {
            if (!shift.Night || shift.Station != station)
                continue;

            var current = shift;
            args.Verbs.Add(new InteractionVerb
            {
                DoContactInteraction = false,
                Text = Loc.GetString(shift.DayOverrides.Contains(apc.Comp) ? "pirate-nightshift-auto" : "pirate-nightshift-day"),
                Act = () =>
                {
                    if (!current.Night || !_access.IsAllowed(user, apc.Owner) ||
                        StationSystem.GetOwningStation(apc.Owner) != current.Station)
                        return;

                    if (!current.DayOverrides.Add(apc.Comp))
                        current.DayOverrides.Remove(apc.Comp);

                    Refresh(current);
                },
            });
            return;
        }
    }

    protected override void ActiveTick(EntityUid uid, NightShiftRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        // Pick up new fixtures and rewired APCs without polling during normal shifts.
        if (component.Night && Timing.CurTime >= component.NextRefresh)
            Refresh(component);
    }

    private void Refresh(NightShiftRuleComponent shift)
    {
        shift.NextRefresh = Timing.CurTime + TimeSpan.FromSeconds(10);
        var query = EntityQueryEnumerator<PoweredLightComponent, ApcPowerReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var light, out var receiver, out var xform))
        {
            var dim = CompOrNull<StationMemberComponent>(xform.GridUid)?.Station == shift.Station &&
                      receiver.Provider?.Net is ApcNet net && net.Apcs.Count > 0 &&
                      (shift.DayOverrides.Count == 0 || !net.Apcs.Exists(shift.DayOverrides.Contains));

            if (dim ? shift.Dimmed.Add(uid) : shift.Dimmed.Remove(uid))
                _lights.SetNightLighting((uid, light), dim);
        }
    }
}
