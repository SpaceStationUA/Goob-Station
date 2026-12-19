// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2232.

using System.Numerics;
using Content.Goobstation.Common.Cloning;
using Content.Goobstation.Shared.CloneProjector.Clone;
using Content.Server._Pirate.Crewlet;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Roles;
using Content.Server.StationEvents.Events;
using Content.Shared.Chat;
using Content.Shared.Cloning;
using Content.Shared.Cloning.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents;

[RegisterComponent, Access(typeof(CrewletOmenRule))]
public sealed partial class CrewletOmenRuleComponent : Component
{
    public EntityUid? Host;
    public EntityUid? Station;
    public bool Warned;
    public float Elapsed;
}

public sealed class CrewletOmenRule : StationEventSystem<CrewletOmenRuleComponent>
{
    [Dependency] private readonly CrewletSystem _crewlet = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly RoleSystem _role = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly ProtoId<CloningSettingsPrototype> Settings = "Crewlet";
    private static readonly ProtoId<SpeciesPrototype> Plasmaman = "Plasmaman";

    protected override void Started(EntityUid uid, CrewletOmenRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (!TryGetRandomStation(out var station))
            return;

        var candidates = new List<EntityUid>();
        var query = EntityQueryEnumerator<ActorComponent, HumanoidAppearanceComponent, MobStateComponent>();
        while (query.MoveNext(out var target, out _, out var appearance, out var mobState))
        {
            if (mobState.CurrentState != MobState.Alive || !IsEligible(target, station.Value, appearance))
                continue;

            var attempt = new CloningAttemptEvent(PrototypeManager.Index(Settings));
            RaiseLocalEvent(target, ref attempt);
            if (!attempt.Cancelled)
                candidates.Add(target);
        }

        if (candidates.Count == 0)
            return;

        var host = RobustRandom.Pick(candidates);
        component.Host = host;
        component.Station = station;
        SpawnAttachedTo("CrewletOmenGlow", new EntityCoordinates(host, Vector2.Zero));
    }

    private bool IsEligible(EntityUid target, EntityUid station, HumanoidAppearanceComponent appearance)
    {
        // Crewlets spawn without protective gear, so a plasmaman would ignite in station air.
        return appearance.Species != Plasmaman
               && !HasComp<UncloneableComponent>(target)
               && !HasComp<HolographicCloneComponent>(target)
               && !HasComp<CrewletComponent>(target)
               && !HasComp<CrewletOwnerComponent>(target)
               && !_containers.IsEntityInContainer(target)
               && StationSystem.GetOwningStation(target) == station
               && _mind.TryGetMind(target, out var mind, out var mindComp)
               && mindComp.UserId != null && !_role.MindIsAntagonist(mind);
    }

    protected override void ActiveTick(EntityUid uid, CrewletOmenRuleComponent component,
        GameRuleComponent gameRule, float frameTime)
    {
        if (component.Host is not { } host || component.Station is not { } station)
            return;

        component.Elapsed += frameTime;
        if (component.Elapsed < (component.Warned ? 7f : 3f))
            return;

        if (!TryComp<ActorComponent>(host, out var actor)
            || !TryComp<MobStateComponent>(host, out var state) || state.CurrentState != MobState.Alive
            || !TryComp<HumanoidAppearanceComponent>(host, out var appearance)
            || !IsEligible(host, station, appearance))
        {
            component.Host = null;
            return;
        }

        if (!component.Warned)
        {
            component.Warned = true;
            var message = Loc.GetString("crewlet-omen-warning");
            _popup.PopupEntity(message, host, host, PopupType.MediumCaution);
            ChatManager.ChatMessageToOne(ChatChannel.Local, message,
                Loc.GetString("crewlet-omen-warning-chat", ("message", message)), default, false,
                actor.PlayerSession.Channel, Color.FromHex("#a4262c"));
            return;
        }

        component.Host = null;
        if (!PrototypeManager.Resolve(appearance.Species, out var species))
            return;

        // Respect cloning blockers but copy appearance only. Pirate's full CloningEvent also
        // grants achievements, transfers some roles and can duplicate innate radio keys.
        var attempt = new CloningAttemptEvent(PrototypeManager.Index(Settings));
        RaiseLocalEvent(host, ref attempt);
        if (attempt.Cancelled)
            return;

        var clone = Spawn(species.Prototype, _transform.GetMapCoordinates(host));
        _appearance.CloneAppearance(host, clone, appearance);
        _crewlet.Bind(host, clone);
        SpawnAttachedTo("CrewletFlare", new EntityCoordinates(host, Vector2.Zero));
        var hint = Loc.GetString("crewlet-commands");
        ChatManager.ChatMessageToOne(ChatChannel.Local, hint, hint, default, false, actor.PlayerSession.Channel);
    }
}
