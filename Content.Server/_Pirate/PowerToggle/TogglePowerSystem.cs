using Content.Server.Power.Components;
using Content.Server.Wires;
using Content.Shared.Examine;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Sound;
using Content.Shared.Sound.Components;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.PowerToggle;

// Pirate: use server verbs so the engine authenticates the actor and rechecks interaction.
public sealed class TogglePowerSystem : EntitySystem
{
    [Dependency] private readonly WiresSystem _wires = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedEmitSoundSystem _emitSound = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TogglePowerComponent, GetVerbsEvent<AlternativeVerb>>(OnAlternativeVerb);
        SubscribeLocalEvent<TogglePowerComponent, GetVerbsEvent<Verb>>(OnVerb);
        SubscribeLocalEvent<TogglePowerComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<TogglePowerComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<ApcPowerReceiverComponent>(ent, out var receiver))
            return;

        args.PushMarkup(Loc.GetString(receiver.PowerDisabled ? "power-toggle-status-off" : "power-toggle-status-on"));
    }

    private void OnVerb(Entity<TogglePowerComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (ent.Comp.AltModeEnabled || !args.CanAccess || !args.CanInteract || args.Hands == null ||
            HasComp<PowerSwitchComponent>(ent) || !TryComp<ApcPowerReceiverComponent>(ent, out var power) || !power.NeedsPower)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("power-toggle-verb"),
            Act = () => Toggle(ent)
        });
    }

    private void OnAlternativeVerb(Entity<TogglePowerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!ent.Comp.AltModeEnabled || !args.CanAccess || !args.CanInteract || args.Hands == null ||
            HasComp<PowerSwitchComponent>(ent) || !TryComp<ApcPowerReceiverComponent>(ent, out var power) || !power.NeedsPower)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("power-toggle-verb"),
            Act = () => Toggle(ent),
            Priority = -100
        });
    }

    private void Toggle(Entity<TogglePowerComponent> ent)
    {
        if (_timing.CurTime < ent.Comp.NextToggle || !TryComp<ApcPowerReceiverComponent>(ent, out var receiver))
            return;

        if (receiver.PowerDisabled && TryComp<WiresComponent>(ent, out var wires))
        {
            // A manual switch cannot restore a cut or pulsed power line.
            if (_wires.TryGetData<bool>(ent, PowerWireActionKey.Pulsed, out var pulsed, wires) && pulsed ||
                _wires.TryGetData<int>(ent, PowerWireActionKey.CutWires, out var cut, wires) &&
                _wires.TryGetData<int>(ent, PowerWireActionKey.WireCount, out var total, wires) && cut > 0 && cut == total)
                return;
        }

        var ev = new AttemptTogglePowerEvent(receiver.PowerDisabled);
        RaiseLocalEvent(ent.Owner, ref ev);
        if (ev.Cancelled)
            return;

        ent.Comp.NextToggle = _timing.CurTime + ent.Comp.ToggleInterval;
        SetPower(ent, ev.Powered);
    }

    public void SetPower(Entity<TogglePowerComponent> ent, bool powered)
    {
        if (!TryComp<ApcPowerReceiverComponent>(ent, out var receiver) || receiver.PowerDisabled == !powered)
            return;

        _power.SetPowerDisabled(ent.Owner, !powered, receiver);
        if ((powered ? ent.Comp.TurnOnSound : ent.Comp.TurnOffSound) is { } sound)
            _audio.PlayPvs(sound, ent);

        if (TryComp<SpamEmitSoundComponent>(ent, out var spam))
            _emitSound.SetEnabled((ent.Owner, spam), powered);
    }
}
