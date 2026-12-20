// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.CartridgeLoader;
using Content.Shared.Mobs.Systems;
using Content.Shared.PDA;
using Robust.Shared.GameStates;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StationRadio.Systems;

[RegisterComponent]
public sealed partial class PdaRadioCartridgeComponent : Component
{
    public EntityUid? Server;
}

/// <summary>Only a cartridge currently being listened to acts as a receiver.</summary>
public sealed class PdaRadioSystem : EntitySystem
{
    [Dependency] private readonly StationRadioReceiverSystem _radio = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PdaRadioCartridgeComponent, CartridgeMessageEvent>(OnMessage);
        SubscribeLocalEvent<StationRadioReceiverComponent, ComponentGetStateAttemptEvent>(OnGetStateAttempt);
    }

    private void OnGetStateAttempt(Entity<StationRadioReceiverComponent> ent, ref ComponentGetStateAttemptEvent args)
    {
        if (ent.Comp.PersonalListener is { } listener && args.Player?.AttachedEntity != listener)
            args.Cancelled = true;
    }

    private bool IsCarried(EntityUid program, EntityUid listener) =>
        HasComp<ActorComponent>(listener) && !_mobs.IsDead(listener) &&
        TryComp<CartridgeComponent>(program, out var cartridge) && cartridge.LoaderUid is { } pda &&
        HasComp<PdaComponent>(pda) && _transform.ContainsEntity(listener, pda);

    private void OnMessage(Entity<PdaRadioCartridgeComponent> ent, ref CartridgeMessageEvent args)
    {
        if (args is not PdaRadioMessage message || !float.IsFinite(message.Volume) ||
            !TryGetEntity(args.LoaderUid, out var pda) ||
            !TryComp<CartridgeLoaderComponent>(pda, out var loader) || loader.ActiveProgram != ent.Owner ||
            !_ui.IsUiOpen(pda.Value, PdaUiKey.Key, args.Actor) || !IsCarried(ent.Owner, args.Actor))
            return;

        if (TryComp<StationRadioReceiverComponent>(ent.Owner, out var current))
        {
            if (current.PersonalListener == args.Actor && message.Enabled)
            {
                _radio.SetVolume((ent.Owner, current), message.Volume);
                return;
            }

            RemComp<StationRadioReceiverComponent>(ent.Owner);
        }

        if (!message.Enabled)
            return;

        // Switching PDAs also stops the previous one, even when it is in a backpack.
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, PdaRadioCartridgeComponent>();
        while (query.MoveNext(out var uid, out var receiver, out _))
        {
            if (receiver.PersonalListener == args.Actor)
            {
                RemComp<StationRadioReceiverComponent>(uid);
                break;
            }
        }

        var radio = new StationRadioReceiverComponent
        {
            PersonalListener = args.Actor,
            ToggleOnActivate = false,
            Volume = Math.Clamp(message.Volume, 0f, 1f),
        };
        AddComp(ent.Owner, radio);
        Tune(ent, radio, true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(0.2);
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, PdaRadioCartridgeComponent>();
        while (query.MoveNext(out var uid, out var receiver, out var cartridge))
        {
            if (receiver.PersonalListener is not { } listener || !IsCarried(uid, listener))
            {
                RemCompDeferred<StationRadioReceiverComponent>(uid);
                continue;
            }

            Tune((uid, cartridge), receiver);
        }
    }

    private void Tune(Entity<PdaRadioCartridgeComponent> ent, StationRadioReceiverComponent radio, bool initial = false)
    {
        // A mobile radio can change coverage without a mixer or transmitter event.
        var server = Transform(ent.Owner).GridUid != null && _radio.TryGetPoweredGridServer(ent.Owner, out var uid)
            ? uid
            : null;
        if (!initial && ent.Comp.Server == server)
            return;

        ent.Comp.Server = server;
        _radio.TuneReceiver((ent.Owner, radio), CompOrNull<StationRadioServerComponent>(server));
    }
}
