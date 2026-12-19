// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Linq;
using Content.Server._EinsteinEngines.Language;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Popups;
using Content.Server.Speech.Components;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Robust.Server.Player;

namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class AnimalRecruiterComponent : Component;

[RegisterComponent]
public sealed partial class AnimalHandlerComponent : Component
{
    public EntityUid? Recruit;
}

[RegisterComponent]
public sealed partial class AnimalRecruitComponent : Component
{
    public string HandlerName = string.Empty;
}

/// <summary>Impstation's animal kit uses a single-purpose applicator here so a split solution can't recruit extra pets.</summary>
public sealed class AnimalRecruitmentSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly GhostRoleSystem _ghosts = default!;
    [Dependency] private readonly LanguageSystem _languages = default!;
    [Dependency] private readonly MobStateSystem _state = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPlayerManager _players = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AnimalRecruiterComponent, AfterInteractEvent>(OnRecruit);
        SubscribeLocalEvent<AnimalRecruitComponent, MindAddedMessage>(OnMindAdded);
    }

    private void OnRecruit(Entity<AnimalRecruiterComponent> item, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target ||
            EntityManager.IsQueuedForDeletion(item) || !_hands.IsHolding(args.User, item))
            return;

        args.Handled = true;
        // Keep the reservation on the mind through body swaps. A dead recruit can still be revived.
        if (!_minds.TryGetMind(args.User, out var mind, out _) || !_roles.MindHasRole<TraitorRoleComponent>(mind) ||
            TryComp<AnimalHandlerComponent>(mind, out var handler) && Exists(handler.Recruit) ||
            MetaData(target).EntityPrototype?.ID is not ("MobMouse" or "MobMouse1" or "MobMouse2" or "MobHamster") ||
            HasComp<StealTargetComponent>(target) || HasComp<AnimalRecruitComponent>(target) ||
            !_state.IsAlive(target) || TryComp<MindContainerComponent>(target, out var container) && container.HasMind ||
            !TryComp<GhostRoleComponent>(target, out var role) || role.Taken ||
            !HasComp<GhostTakeoverAvailableComponent>(target) ||
            role.MindRoles.Any(r => r.Id is not ("MindRoleGhostRoleNeutral" or "MindRoleGhostRoleSentientAnimal")))
        {
            _popup.PopupEntity(Loc.GetString("pirate-animal-invalid"), item, args.User);
            return;
        }

        EnsureComp<AnimalHandlerComponent>(mind).Recruit = target;
        AddComp<AnimalRecruitComponent>(target).HandlerName = Name(args.User);
        // A ghost that signed up for a normal mouse must not inherit an antagonist role from an old raffle.
        _ghosts.UnregisterGhostRole((target, role));
        role.RoleName = "pirate-animal-role-name";
        role.RoleDescription = "pirate-animal-role-description";
        role.RoleRules = "pirate-animal-role-rules";
        role.MindRoles = ["MindRoleGhostRoleTeamAntagonist"];
        RemComp<ReplacementAccentComponent>(target);
        _languages.AddLanguage(target, SharedLanguageSystem.FallbackLanguagePrototype);
        _languages.SetLanguage(target, SharedLanguageSystem.FallbackLanguagePrototype);
        _ghosts.RegisterGhostRole((target, role));

        _log.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(args.User):user} recruited {ToPrettyString(target):target} as a Syndicate animal.");
        _popup.PopupEntity(Loc.GetString("pirate-animal-recruited"), target, args.User);
        QueueDel(item);
    }

    private void OnMindAdded(Entity<AnimalRecruitComponent> recruit, ref MindAddedMessage args)
    {
        if (args.Mind.Comp.UserId is { } userId && _players.TryGetSessionById(userId, out var session))
            _chat.DispatchServerMessage(session, Loc.GetString("pirate-animal-handler", ("agent", recruit.Comp.HandlerName)));
    }
}
