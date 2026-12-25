// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningSystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;

    private static readonly SoundPathSpecifier ShutdownSound = new("/Audio/_Pirate/Machines/terminal_success.ogg");
    private DoAfterId? _shutdownDoAfter;

    public bool ShuttingDown => _shutdownDoAfter != null;

    internal void RequestShutdown(EntityUid console, EntityUid user)
    {
        if (ActiveConsole != console || _completed || ShuttingDown)
            return;

        if (!EntityQueryEnumerator<PirateBitrunningSessionComponent>().MoveNext(out _, out _))
        {
            PowerDown(console);
            return;
        }

        // Nova warns the runners before the operator's interruptible 20-second shutdown.
        var request = new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(20),
            new PirateQuantumShutdownDoAfterEvent(), console, target: console)
        {
            BreakOnMove = true,
            MultiplyDelay = false,
        };
        if (!HasComp<DoAfterComponent>(user) || !_doAfter.TryStartDoAfter(request, out _shutdownDoAfter))
        {
            _shutdownDoAfter = null;
            _popup.PopupEntity(Loc.GetString("pirate-quantum-shutdown-unavailable"), console, user);
            return;
        }

        if (!ShuttingDown)
            return;

        _audio.PlayPvs(AlertSound, console, AlertParams);
        _popup.PopupEntity(Loc.GetString("pirate-quantum-shutdown-start", ("operator", user)), console, PopupType.MediumCaution);
        NotifyAll("pirate-bitrunner-domain-shutdown");
        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    internal void OnOperatorClosed(EntityUid console, EntityUid user)
    {
        if (console == ActiveConsole && _shutdownDoAfter?.Uid == user)
            _doAfter.Cancel(_shutdownDoAfter);
    }

    private void OnShutdownDoAfter(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumShutdownDoAfterEvent args)
    {
        if (args.Handled || ent.Owner != ActiveConsole || _shutdownDoAfter != args.DoAfter.Id)
            return;

        args.Handled = true;
        _shutdownDoAfter = null;
        if (args.Cancelled || !HasComp<ActorComponent>(args.User) || !_access.IsAllowed(args.User, ent.Owner))
        {
            ShutdownInterrupted(ent.Owner);
            return;
        }

        PowerDown(ent.Owner);
    }

    private void ShutdownInterrupted(EntityUid console)
    {
        _shutdownDoAfter = null;
        _popup.PopupEntity(Loc.GetString("pirate-quantum-shutdown-interrupted"), console);
        NotifyAll("pirate-bitrunner-domain-shutdown-interrupted");
        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private void PowerDown(EntityUid console)
    {
        _audio.PlayPvs(ShutdownSound, console, AlertParams);
        _popup.PopupEntity(Loc.GetString("pirate-quantum-shutdown-stopped"), console);
        UnloadDomain();
    }

    private void ClearShutdown()
    {
        if (_shutdownDoAfter is not { } pending)
            return;

        // Cancel raises the event synchronously. A win or forced unload already superseded it.
        _shutdownDoAfter = null;
        _doAfter.Cancel(pending);
    }

    private void OnSafeExitVerbs(Entity<PirateBitrunningAvatarComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!_completed || args.User != ent.Owner || !args.CanInteract)
            return;

        var owner = ent.Comp.OwnerBody;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("pirate-bitrunner-domain-safe-exit"),
            Act = () =>
            {
                if (_completed && TryComp<PirateBitrunningSessionComponent>(owner, out var session) &&
                    session.Console == ActiveConsole && session.Avatar == ent.Owner)
                    EndSession(owner, session, causeDamage: false);
            },
        });
    }
}
