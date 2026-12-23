using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using System.Linq;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Utility;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.Roles;
using Content.Shared.Power;
using Content.Shared.Verbs;
using Robust.Server.Player;
using Robust.Shared.Player;
using Content.Server.Roles.Jobs;
using Content.Server.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateQuantumConsoleSystem : EntitySystem
{
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly JobSystem _job = default!;

    private static readonly List<PirateQuantumConsoleDomainState> Domains = new()
    {
        new()
        {
            Id = "gondola_asteroid",
            Name = "Gondola Asteroid",
            Desc = "An asteroid home to a bountiful forest of gondolas. Peaceful.",
            Difficulty = 0,
            Cost = 0,
            Reward = 1,
        },
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateQuantumConsoleComponent, GetVerbsEvent<ActivationVerb>>(OnGetVerbs);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<RoleAddedEvent>(OnRoleAdded);
        SubscribeLocalEvent<RoleRemovedEvent>(OnRoleRemoved);
        Subs.BuiEvents<PirateQuantumConsoleComponent>(PirateQuantumConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<PirateQuantumConsoleSetDomainMessage>(OnSetDomain);
            subs.Event<PirateQuantumConsoleStopDomainMessage>(OnStopDomain);
        });
    }

    private void OnGetVerbs(Entity<PirateQuantumConsoleComponent> ent, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !this.IsPowered(ent.Owner, EntityManager))
            return;

        var user = args.User;
        args.Verbs.Add(new ActivationVerb
        {
            Text = "quantum console",
            Act = () =>
            {
                if (!CheckAccess(ent, user))
                    return;

                if (FindServer(ent.Owner) is null)
                {
                    _popup.PopupEntity("Please install a quantum server in any tile next to this console.", ent.Owner, user, PopupType.SmallCaution);
                    return;
                }

                _ui.TryOpenUi(ent.Owner, PirateQuantumConsoleUiKey.Key, user);
            },
        });
    }

    private void OnPowerChanged(Entity<PirateQuantumConsoleComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
    }

    private void OnOpened(Entity<PirateQuantumConsoleComponent> ent, ref BoundUIOpenedEvent args)
        => UpdateConsole(ent);

    private void OnRoleAdded(RoleAddedEvent args)
        => UpdateAllConsoles();

    private void OnRoleRemoved(RoleRemovedEvent args)
        => UpdateAllConsoles();

    private void OnSetDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleSetDomainMessage args)
    {
        if (!CheckAccess(ent, args.Actor))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        var comp = ent.Comp;
        if (comp.ActiveDomain != null)
            return;

        var requestedId = args.Id;
        var domain = Domains.FirstOrDefault(d => d.Id == requestedId);
        if (domain == null)
            return;

        if (comp.Stars < UnlockThreshold(domain.Difficulty))
            return;
        if (comp.Stars < domain.Cost)
            return;

        comp.ActiveDomain = domain.Id;
        UpdateAllConsoles();
    }

    private void OnStopDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleStopDomainMessage args)
    {
        if (!CheckAccess(ent, args.Actor))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        var comp = ent.Comp;
        if (comp.ActiveDomain == null)
            return;

        comp.ActiveDomain = null;
        UpdateAllConsoles();
    }

    private bool CheckAccess(EntityUid console, EntityUid user)
    {
        if (!this.IsPowered(console, EntityManager))
            return false;

        if (_access.IsAllowed(user, console))
            return true;

        _popup.PopupEntity("Access denied.", console, user, PopupType.SmallCaution);
        return false;
    }

    public void UpdateAllConsoles()
    {
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_ui.IsUiOpen(uid, PirateQuantumConsoleUiKey.Key))
                UpdateConsole((uid, comp));
        }
    }

    private void UpdateConsole(Entity<PirateQuantumConsoleComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, PirateQuantumConsoleUiKey.Key))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        var state = new PirateQuantumConsoleState
        {
            Stars = ent.Comp.Stars,
            ActiveDomain = ent.Comp.ActiveDomain,
            Occupants = ent.Comp.ActiveDomain != null ? CountBitrunners() : 0,
            Domains = Domains.Select(d => new PirateQuantumConsoleDomainState
            {
                Id = d.Id,
                Name = d.Name,
                Desc = d.Desc,
                Difficulty = d.Difficulty,
                Cost = d.Cost,
                Reward = d.Reward,
            }).ToList(),
        };

        _ui.SetUiState(ent.Owner, PirateQuantumConsoleUiKey.Key, state);
    }

    private int CountBitrunners()
    {
        var count = 0;
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is null)
                continue;

            if (!_mind.TryGetMind(session, out var mindId, out _))
                continue;

            if (_job.MindTryGetJob(mindId, out var job) && job?.ID == "Bitrunner")
                count++;
        }
        return count;
    }

    private static readonly int[] UnlockThresholds = { 0, 1, 5, 10 };

    private static int UnlockThreshold(int difficulty)
        => difficulty >= 0 && difficulty < UnlockThresholds.Length
            ? UnlockThresholds[difficulty]
            : int.MaxValue;

    private EntityUid? FindServer(EntityUid console)
    {
        if (!EntityManager.TryGetComponent<TransformComponent>(console, out var consoleXform))
            return null;

        foreach (var (uid, _) in EntityManager.EntityQueryEnumerator<PirateQuantumServerComponent>())
        {
            if (!EntityManager.TryGetComponent<TransformComponent>(uid, out var serverXform))
                continue;

            if (consoleXform.GridUid != serverXform.GridUid)
                continue;

            if (consoleXform.GridUid is null && consoleXform.MapID != serverXform.MapID)
                continue;

            if (!this.IsPowered(uid, EntityManager))
                continue;

            return uid;
        }

        return null;
    }
}
