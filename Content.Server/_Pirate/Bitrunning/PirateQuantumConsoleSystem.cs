using System.Linq;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Roles;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateQuantumConsoleSystem : EntitySystem
{
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly PirateBitrunningSystem _bitrunning = default!;

    private static readonly int[] UnlockThresholds = { 0, 1, 5, 10 };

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
        new()
        {
            Id = "beach_bar",
            Name = "Beach Bar",
            Desc = "A cheerful seaside haven where friendly skeletons serve up drinks. Say, how'd you guys get so dead?",
            Difficulty = 0,
            Cost = 0,
            Reward = 1,
        },
        new()
        {
            Id = "breeze_bay",
            Name = "Breeze Bay",
            Desc = "A beach front town with a large forest to the north.",
            Difficulty = 0,
            Cost = 0,
            Reward = 3,
        },
        new()
        {
            Id = "grasslands_hunt",
            Name = "Grasslands Hunt",
            Desc = "A peaceful hunt in the wilderness.",
            Difficulty = 0,
            Cost = 0,
            Reward = 1,
            Modular = true,
        },
        new()
        {
            Id = "vaporwave",
            Name = "Cosmic Vestige",
            Desc = "Suspended in the silent void of space, the Neon Relic is a haunting echo of a retro-futuristic era. Hang out, enjoy the view.",
            Difficulty = 0,
            Cost = 20,
            Reward = 6,
        },
        new()
        {
            Id = "clown_planet",
            Name = "Clown Planet",
            Desc = "In the deep, dark reaches of space, there is only Honk.",
            Difficulty = 1,
            Cost = 1,
            Reward = 3,
        },
        new()
        {
            Id = "heretic_hunt",
            Name = "Heretical Hunt",
            Desc = "Betray your fellow man to achieve ultimate power.",
            Difficulty = 1,
            Cost = 1,
            Reward = 3,
        },
        new()
        {
            Id = "meta_central",
            Name = "Meta Central",
            Desc = "Every so often, workers demand rights from Nanotrasen. This is unprofitable.",
            Difficulty = 1,
            Cost = 1,
            Reward = 3,
            Modular = true,
            AnnounceGhosts = true,
        },
        new()
        {
            Id = "pipedream",
            Name = "Disposal Pipe Factory",
            Desc = "An abandoned and infested factory manufacturing disposal pipes.",
            Difficulty = 1,
            Cost = 1,
            Reward = 3,
            Modular = true,
        },
        new()
        {
            Id = "stairs_and_cliffs",
            Name = "Glacier Grind",
            Desc = "A treacherous climb few calves can survive. Great cardio though.",
            Difficulty = 1,
            Cost = 1,
            Reward = 4,
            HasSecondaryObjectives = true,
        },
        new()
        {
            Id = "xeno_nest",
            Name = "Xeno Infestation",
            Desc = "Our ship scanners have detected lifeforms of unknown origin. Friendly attempts to contact them have failed.",
            Difficulty = 1,
            Cost = 1,
            Reward = 3,
            Modular = true,
        },
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateQuantumConsoleComponent, GetVerbsEvent<ActivationVerb>>(OnGetVerbs);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, MapInitEvent>(OnConsoleMapInit);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, ActivatableUIOpenAttemptEvent>(OnUiOpenAttempt);
        SubscribeLocalEvent<PirateQuantumServerComponent, MapInitEvent>(OnServerMapInit);
        SubscribeLocalEvent<PirateQuantumServerComponent, ComponentShutdown>(OnServerShutdown);
        SubscribeLocalEvent<PirateQuantumServerComponent, PowerChangedEvent>(OnServerPowerChanged);
        SubscribeLocalEvent<RoleAddedEvent>(OnRoleAdded);
        SubscribeLocalEvent<RoleRemovedEvent>(OnRoleRemoved);
        SubscribeLocalEvent<PirateQuantumConsoleUpdateEvent>(OnConsoleUpdateRequest);
        Subs.BuiEvents<PirateQuantumConsoleComponent>(PirateQuantumConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<PirateQuantumConsoleSetDomainMessage>(OnSetDomain);
            subs.Event<PirateQuantumConsoleStopDomainMessage>(OnStopDomain);
            subs.Event<PirateQuantumConsoleRandomizeMessage>(OnRandomizeDomain);
            subs.Event<PirateQuantumConsoleBroadcastMessage>(OnToggleBroadcast);
            subs.Event<PirateQuantumConsoleRefreshMessage>(OnRefresh);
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
                    _popup.PopupClient(Loc.GetString("pirate-quantum-console-no-server"), ent.Owner, user, PopupType.MediumCaution);
                    return;
                }

                _ui.TryOpenUi(ent.Owner, PirateQuantumConsoleUiKey.Key, user);
            },
        });
    }

    private void OnUiOpenAttempt(Entity<PirateQuantumConsoleComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || FindServer(ent.Owner) is not null)
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString("pirate-quantum-console-no-server"), ent.Owner, args.User, PopupType.MediumCaution);
    }

    private void OnPowerChanged(Entity<PirateQuantumConsoleComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);

        UpdateConnection(ent);
    }

    private void OnConsoleMapInit(Entity<PirateQuantumConsoleComponent> ent, ref MapInitEvent args)
    {
        UpdateConnection(ent);
    }

    private void OnServerMapInit(Entity<PirateQuantumServerComponent> ent, ref MapInitEvent args)
    {
        UpdateAllConnections();
    }

    private void OnServerShutdown(Entity<PirateQuantumServerComponent> ent, ref ComponentShutdown args)
    {
        UpdateAllConnections();
    }

    private void OnServerPowerChanged(Entity<PirateQuantumServerComponent> ent, ref PowerChangedEvent args)
    {
        UpdateAllConnections();
    }

    private void UpdateAllConnections()
    {
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            UpdateConnection((uid, comp));
        }
    }

    private void UpdateConnection(Entity<PirateQuantumConsoleComponent> ent)
    {
        var connected = FindServer(ent.Owner) is not null;
        if (ent.Comp.Connected == connected)
            return;

        ent.Comp.Connected = connected;
        Dirty(ent.Owner, ent.Comp);

        if (!connected && _ui.IsUiOpen(ent.Owner, PirateQuantumConsoleUiKey.Key))
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
    }

    private void OnConsoleUpdateRequest(PirateQuantumConsoleUpdateEvent args) => UpdateAllConsoles();

    private void OnOpened(Entity<PirateQuantumConsoleComponent> ent, ref BoundUIOpenedEvent args)
        => UpdateConsole(ent);

    private void OnRoleAdded(RoleAddedEvent args) => UpdateAllConsoles();

    private void OnRoleRemoved(RoleRemovedEvent args) => UpdateAllConsoles();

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
        comp.Randomized = false;

        if (!_bitrunning.EnsureMap(domain.Id))
        {
            comp.ActiveDomain = null;
            _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-failed"), ent.Owner, args.Actor, PopupType.MediumCaution);
            UpdateAllConsoles();
            return;
        }

        _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-loaded", ("name", domain.Name)), ent.Owner, PopupType.Medium);
        UpdateAllConsoles();
    }

    private void OnRandomizeDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleRandomizeMessage args)
    {
        if (!CheckAccess(ent, args.Actor))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        var comp = ent.Comp;
        if (comp.ActiveDomain != null || comp.Stars < 1)
            return;

        var pool = Domains
            .Where(d => comp.Stars >= UnlockThreshold(d.Difficulty) && comp.Stars >= d.Cost)
            .ToList();

        if (pool.Count == 0)
            return;

        var picked = _random.Pick(pool);
        comp.ActiveDomain = picked.Id;
        comp.Randomized = true;

        if (!_bitrunning.EnsureMap(picked.Id))
        {
            comp.ActiveDomain = null;
            comp.Randomized = false;
            _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-failed"), ent.Owner, args.Actor, PopupType.MediumCaution);
            UpdateAllConsoles();
            return;
        }

        _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-loaded", ("name", "???")), ent.Owner, PopupType.Medium);
        UpdateAllConsoles();
    }

    private void OnToggleBroadcast(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleBroadcastMessage args)
    {
        if (!CheckAccess(ent, args.Actor))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        ent.Comp.Broadcast = !ent.Comp.Broadcast;
        UpdateAllConsoles();
    }

    private void OnRefresh(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleRefreshMessage args)
    {
        if (!CheckAccess(ent, args.Actor))
            return;

        if (FindServer(ent.Owner) is null)
        {
            _ui.CloseUi(ent.Owner, PirateQuantumConsoleUiKey.Key);
            return;
        }

        UpdateConsole(ent);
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
        comp.Randomized = false;
        _bitrunning.UnloadDomain();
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

        var clients = GetClients();

        var state = new PirateQuantumConsoleState
        {
            Stars = ent.Comp.Stars,
            ActiveDomain = ent.Comp.ActiveDomain,
            Broadcast = ent.Comp.Broadcast,
            Randomized = ent.Comp.Randomized,
            Occupants = clients.Count,
            Clients = clients,
            Domains = Domains.Select(d => new PirateQuantumConsoleDomainState
            {
                Id = d.Id,
                Name = d.Name,
                Desc = d.Desc,
                Difficulty = d.Difficulty,
                Cost = d.Cost,
                Reward = d.Reward,
                Modular = d.Modular,
                HasSecondaryObjectives = d.HasSecondaryObjectives,
                AnnounceGhosts = d.AnnounceGhosts,
            }).ToList(),
        };

        _ui.SetUiState(ent.Owner, PirateQuantumConsoleUiKey.Key, state);
    }

    private List<PirateQuantumConsoleClientState> GetClients()
    {
        var clients = new List<PirateQuantumConsoleClientState>();
        if (GetActiveDomain() == null)
            return clients;

        var query = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (query.MoveNext(out var owner, out var session))
        {
            if (session.Avatar is not { } avatar || Deleted(avatar))
                continue;

            var client = new PirateQuantumConsoleClientState
            {
                Pilot = MetaData(owner).EntityName,
                Avatar = MetaData(avatar).EntityName,
                Health = 100f,
            };

            if (TryComp<DamageableComponent>(avatar, out var damageable))
            {
                client.Health = Math.Clamp(100f - damageable.TotalDamage.Float(), -100f, 100f);
                client.Brute = GetGroupDamage(damageable, "Brute");
                client.Burn = GetGroupDamage(damageable, "Burn");
                client.Toxin = GetGroupDamage(damageable, "Toxin");
                client.Oxy = GetGroupDamage(damageable, "Asphyxiation");
            }

            clients.Add(client);
        }

        return clients;
    }

    private PirateQuantumConsoleComponent? GetActiveDomain()
    {
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.ActiveDomain != null)
                return comp;
        }

        return null;
    }

    private static float GetGroupDamage(DamageableComponent damageable, string group)
        => damageable.DamagePerGroup.TryGetValue(group, out var value) ? value.Float() : 0f;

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
