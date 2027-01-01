// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Input;
using Content.Shared.ActionBlocker;
using Content.Shared.Movement.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.Lockpicking;

public abstract class SharedLockpickingSystem : EntitySystem
{
    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private static readonly SoundSpecifier KeySound = new SoundPathSpecifier("/Audio/Machines/quickbeep.ogg");
    private static readonly SoundSpecifier FumbleSound = new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg");

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LockpickingComponent, UpdateCanMoveEvent>(OnMoveAttempt);
        SubscribeLocalEvent<LockpickingComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<LockpickingComponent, ComponentShutdown>(OnShutdown);
        ArrowSequence.Bind<SharedLockpickingSystem>(OnArrow);
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<SharedLockpickingSystem>();
        base.Shutdown();
    }

    private void OnStartup(Entity<LockpickingComponent> ent, ref ComponentStartup args)
    {
        _blocker.UpdateCanMove(ent);
    }

    private void OnShutdown(Entity<LockpickingComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            _blocker.UpdateCanMove(ent);
    }

    private void OnMoveAttempt(Entity<LockpickingComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.Cancel();
    }

    private void OnArrow(EntityUid user, Direction direction, IFullInputCmdMessage message)
    {
        if (!TryComp<LockpickingComponent>(user, out var game)
            || Timing.CurTime >= game.Deadline
            || game.Progress >= game.Sequence.Length || game.Fumbles >= LockpickingComponent.Attempts)
            return;

        if (game.Sequence[game.Progress] == direction)
        {
            _audio.PlayLocal(KeySound, user, user,
                KeySound.Params.WithPitchScale(ArrowSequence.KeyPitch(game.Progress, game.Sequence.Length)));
            game.Progress++;
        }
        else
        {
            _audio.PlayLocal(FumbleSound, user, user);
            game.Progress = 0;
            game.Fumbles++;
        }

        Dirty(user, game);
        if (game.Progress == game.Sequence.Length || game.Fumbles == LockpickingComponent.Attempts)
            OnRowEnded((user, game));
    }

    // The server chooses the next row or resolves the attempt.
    protected virtual void OnRowEnded(Entity<LockpickingComponent> ent) { }
}
