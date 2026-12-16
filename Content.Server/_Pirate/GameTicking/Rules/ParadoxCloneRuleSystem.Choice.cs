// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Mind.Filters;
using Content.Server._Pirate.ParadoxClone;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.EUI;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Ghost;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.GameTicking.Rules;

public sealed partial class ParadoxCloneRuleSystem
{
    [Dependency] private readonly EuiManager _eui = default!;
    [Dependency] private readonly AntagSelectionSystem _antags = default!;
    [Dependency] private readonly GhostRoleSystem _ghostRoles = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedIdCardSystem _cards = default!;

    private readonly Dictionary<ICommonSession, ParadoxCloneChoiceEui> _pending = new();
    private readonly ObjectiveImmuneFilter _immune = new();

    internal ParadoxCloneChoiceEui? GetChoice(ICommonSession player) => _pending.GetValueOrDefault(player);

    private void CopyParadoxIdentity(EntityUid original, EntityUid clone)
    {
        if (TryComp<HumanoidAppearanceComponent>(original, out var source) &&
            TryComp<HumanoidAppearanceComponent>(clone, out var appearance))
        {
            _humanoid.SetBarkVoice(clone, source.BarkVoice, appearance);
            Dirty(clone, appearance);
        }

        // Cloning recreates the PDA from its prototype. Only copy the worn card's job display.
        if (!_inventory.TryGetSlotEntity(original, "id", out var originalId) ||
            !_inventory.TryGetSlotEntity(clone, "id", out var cloneId) ||
            !_cards.TryGetIdCard(originalId.Value, out var from) ||
            !_cards.TryGetIdCard(cloneId.Value, out var to))
            return;

        _cards.TryChangeJobTitle(to.Owner, from.Comp.LocalizedJobTitle, to.Comp);
        to.Comp.JobIcon = from.Comp.JobIcon;
        Dirty(to);
    }

    private void InitializeChoice()
    {
        SubscribeLocalEvent<PlayerDetachedEvent>(ev =>
        {
            if (_pending.TryGetValue(ev.Player, out var ui) && ui.Ghost == ev.Entity)
                ui.Close();
        });
        SubscribeLocalEvent<GameRunLevelChangedEvent>(ev =>
        {
            if (ev.New == GameRunLevel.InRound)
                return;

            foreach (var ui in _pending.Values.ToArray())
                ui.Close();
        });
    }

    internal EntityUid? GetOriginalMind(EntityUid body)
    {
        if (TerminatingOrDeleted(body) || !_mind.TryGetMind(body, out var mind, out var comp)
            || _immune.Filter((mind, comp), null, EntityManager, _mind))
            return null;

        return mind;
    }

    private HashSet<Entity<MindComponent>> GetTargets(ParadoxCloneRuleComponent rule)
    {
        var targets = _mind.GetAliveHumans();
        _mind.FilterMinds(targets, _immune);
        targets.RemoveWhere(mind => mind.Comp.OwnedEntity is not { } body || TerminatingOrDeleted(body)
            || _whitelist.IsWhitelistPass(rule.TargetBlacklist, mind.Owner)
            || _whitelist.IsWhitelistPass(rule.TargetBlacklist, body));
        return targets;
    }

    private bool CanChoose(ICommonSession player, EntityUid ghost)
    {
        return GameTicker.RunLevel == GameRunLevel.InRound && player.Status == SessionStatus.InGame
            && player.AttachedEntity == ghost && !TerminatingOrDeleted(ghost)
            && TryComp<GhostComponent>(ghost, out var comp) && comp.CanTakeGhostRoles;
    }

    internal bool OfferChoice(EntityUid rule, EntityUid spawner, ICommonSession player, AntagSelectionDefinition definition)
    {
        if (player.AttachedEntity is not { } ghost || !CanChoose(player, ghost) || _pending.ContainsKey(player))
            return false;

        var ui = new ParadoxCloneChoiceEui(this, spawner, rule, ghost, definition);
        _pending.Add(player, ui);
        _eui.OpenEui(ui, player);

        // The spawner can outlive its station event, so the timeout is independent of rule ticks.
        Timer.Spawn(TimeSpan.FromMinutes(1), () =>
        {
            if (GetChoice(player) == ui)
                ui.Close();
        });
        return true;
    }

    internal void Choose(ParadoxCloneChoiceEui ui, bool hostile, ParadoxOriginal? original = null)
    {
        if (GetChoice(ui.Player) != ui)
            return;

        if (!CanChoose(ui.Player, ui.Ghost) || TerminatingOrDeleted(ui.Spawner) || TerminatingOrDeleted(ui.Rule)
            || !TryComp<GhostRoleComponent>(ui.Spawner, out var role) || !HasComp<GhostRoleAntagSpawnerComponent>(ui.Spawner)
            || !TryComp<ParadoxCloneRuleComponent>(ui.Rule, out var rule) || rule.OriginalBody != null
            || !TryComp<AntagSelectionComponent>(ui.Rule, out var selection))
        {
            ui.Close();
            return;
        }

        var targets = GetTargets(rule);
        if (targets.Count == 0)
        {
            ChatManager.DispatchServerMessage(ui.Player, Loc.GetString("paradox-clone-choice-empty"));
            ui.Close();
            return;
        }

        if (hostile)
            rule.OriginalBody = _random.Pick(targets).Comp.OwnedEntity;
        else if (original is { } chosen && targets.Any(m => m.Owner == chosen.Mind && m.Comp.OwnedEntity == chosen.Body))
            rule.OriginalBody = chosen.Body;
        else
        {
            // Also refresh the list if the chosen person died or changed bodies during selection.
            var originals = new List<ParadoxOriginal>(targets.Count);
            foreach (var (mind, comp) in targets)
            {
                if (comp.OwnedEntity is { } body)
                    originals.Add(new ParadoxOriginal(mind, body, comp.CharacterName ?? Name(body)));
            }

            ui.Originals.Set(originals);
            ui.StateDirty();
            return;
        }

        // Closing the UI and transferring the mind both trigger cleanup callbacks.
        _pending.Remove(ui.Player);
        ui.Close();
        rule.Hostile = hostile;
        var definition = ui.Definition;
        if (hostile && definition.Briefing is { } briefing)
        {
            briefing.Text = "paradox-clone-role-greeting-hostile";
            definition.Briefing = briefing;
        }

        if (_antags.MakeAntag((ui.Rule, selection), ui.Player, definition, ignoreSpawner: true))
        {
            _ghostRoles.LogTakeover(ui.Player, (ui.Spawner, role));
            return;
        }

        rule.OriginalBody = null;
        rule.OriginalMind = null;
        rule.Hostile = false;
        ReturnRole(ui);
    }

    internal void ChoiceClosed(ParadoxCloneChoiceEui ui)
    {
        if (GetChoice(ui.Player) != ui)
            return;

        _pending.Remove(ui.Player);
        ReturnRole(ui);
    }

    private void ReturnRole(ParadoxCloneChoiceEui ui)
    {
        if (GameTicker.RunLevel == GameRunLevel.InRound && !TerminatingOrDeleted(ui.Rule)
            && !TerminatingOrDeleted(ui.Spawner) && TryComp<GhostRoleComponent>(ui.Spawner, out var role))
            _ghostRoles.RegisterGhostRole((ui.Spawner, role));
    }
}
