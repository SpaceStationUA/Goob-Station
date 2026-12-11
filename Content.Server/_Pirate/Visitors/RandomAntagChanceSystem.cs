// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from https://github.com/impstation/imp-station-14/tree/95948b573ae926cfb5a98498100d8f0d3d704fb8

using Content.Server._Goobstation.Antag;
using Content.Server.Players.PlayTimeTracking;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Roles;
using Content.Shared.Mindshield.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Visitors;

[RegisterComponent]
public sealed partial class RandomAntagChanceComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Rule;

    [DataField(required: true)]
    public float Chance;
}

public sealed class RandomAntagChanceSystem : EntitySystem
{
    [Dependency] private readonly AntagSelectionSystem _antag = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly LastRolledAntagManager _lastRolled = default!;
    [Dependency] private readonly PlayTimeTrackingManager _playTime = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RandomAntagChanceComponent, MindAddedMessage>(OnMindAdded);
    }

    private void OnMindAdded(EntityUid uid, RandomAntagChanceComponent component, MindAddedMessage args)
    {
        if (!_players.TryGetSessionById(args.Mind.Comp.UserId, out var session) || session.AttachedEntity != uid)
            return;

        RemComp<RandomAntagChanceComponent>(uid);
        if (!TryAssign(uid, session, component))
            _roles.MindAddRole(args.Mind.Owner, "MindRoleGhostRoleNeutral", args.Mind.Comp);
    }

    private bool TryAssign(EntityUid uid, ICommonSession session, RandomAntagChanceComponent component)
    {
        // The friendly-only traffic scheduler is shared by the public and disguised greenshifts.
        if ((_ticker.CurrentPreset ?? _ticker.Preset)?.ID is null or "Extended" or "SecretExtended" or "Sandbox"
            || _ticker.IsGameRuleAdded("SpaceTrafficControlFriendlyEventScheduler")
            || !_random.Prob(component.Chance)
            || HasComp<MindShieldComponent>(uid))
            return false;

        var prototype = _prototypes.Index(component.Rule);
        if (!prototype.TryComp<GameRuleComponent>(out var gameRule, EntityManager.ComponentFactory)
            || _players.PlayerCount < gameRule.MinPlayers
            || !prototype.TryComp<AntagSelectionComponent>(out var selection, EntityManager.ComponentFactory)
            || selection.Definitions.Count != 1)
            return false;

        // Check preferences, play time, bans and species before starting any new game rule.
        var definition = selection.Definitions[0];
        if (!_antag.ValidAntagPreference(session, definition.PrefRoles) || !_antag.IsEntityValid(uid, definition))
            return false;

        foreach (var rule in _ticker.GetActiveGameRules())
        {
            if (MetaData(rule).EntityPrototype?.ID != prototype.ID)
                continue;

            var active = Comp<AntagSelectionComponent>(rule);
            return TryAssignVisitor((rule, active), session);
        }

        // Only this visitor is a candidate. Never trigger a second general selection.
        var newRule = _ticker.AddGameRule(prototype.ID);
        var added = Comp<AntagSelectionComponent>(newRule);
        added.AssignmentComplete = true;
        added.Definitions[0] = added.Definitions[0] with { LateJoinAdditional = false };
        if (!TryAssignVisitor((newRule, added), session))
        {
            _ticker.EndGameRule(newRule);
            return false;
        }

        _ticker.StartGameRule(newRule);
        return true;
    }

    private bool TryAssignVisitor(Entity<AntagSelectionComponent> rule, ICommonSession session)
    {
        // The normal lottery resets the player's chance before SecretTP can reject a visitor.
        var definition = rule.Comp.Definitions[0];
        if (rule.Comp.AssignedMinds.Count >= definition.Max
            || !_antag.IsSessionValid(rule, session, definition)
            || !_antag.IsEntityValid(session.AttachedEntity, definition)
            || !_antag.ValidAntagPreference(session, definition.PrefRoles)
            || !_antag.MakeAntag(rule, session, definition))
            return false;

        if (_playTime.TryGetTrackerTimes(session, out _))
            _lastRolled.SetLastRolled(session.UserId, _playTime.GetOverallPlaytime(session));

        return true;
    }
}
