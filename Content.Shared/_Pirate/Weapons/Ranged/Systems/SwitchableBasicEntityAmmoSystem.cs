// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Weapons.Ranged.Components;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.Weapons.Ranged.Systems;

/// <summary>
/// Keeps separate ammo pools and recharge timers for each mode of a basic-entity gun.
/// </summary>
public sealed class SwitchableBasicEntityAmmoSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, AfterAutoHandleStateEvent>(OnAfterAutoHandleState);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, EntityUnpausedEvent>(OnUnpaused);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, TakeAmmoEvent>(OnTakeAmmo);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, GetAmmoCountEvent>(OnGetAmmoCount);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, ExaminedEvent>(OnExamine);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<SwitchableBasicEntityAmmoComponent>();
        var now = _timing.CurTime;

        while (query.MoveNext(out var uid, out var comp))
        {
            if (!TryInit(uid, comp))
                continue;

            var changed = false;

            for (var i = 0; i < comp.Modes.Count; i++)
            {
                var mode = comp.Modes[i];
                if (comp.Counts[i] >= mode.Capacity)
                    continue;

                if (comp.NextRecharge[i] > now)
                    continue;

                var amount = Math.Min(mode.RechargeAmount, mode.Capacity - comp.Counts[i]);
                if (amount <= 0)
                    continue;

                comp.Counts[i] += amount;
                comp.NextRecharge[i] = now + TimeSpan.FromSeconds(mode.RechargeCooldown);
                changed = true;

                if (_net.IsServer)
                    _audio.PlayPvs(mode.RechargeSound, uid);
            }

            if (!changed)
                continue;

            Dirty(uid, comp);
            UpdateVisuals(uid, comp);
        }
    }

    private void OnUnpaused(Entity<SwitchableBasicEntityAmmoComponent> ent, ref EntityUnpausedEvent args)
    {
        for (var i = 0; i < ent.Comp.NextRecharge.Count; i++)
            ent.Comp.NextRecharge[i] += args.PausedTime;

        Dirty(ent);
    }

    private void OnMapInit(Entity<SwitchableBasicEntityAmmoComponent> ent, ref MapInitEvent args)
    {
        TryInit(ent.Owner, ent.Comp);
        ApplyGunMode(ent.Owner, ent.Comp);
        UpdateVisuals(ent.Owner, ent.Comp);
        Dirty(ent);
    }

    private void OnAfterAutoHandleState(Entity<SwitchableBasicEntityAmmoComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!TryInit(ent.Owner, ent.Comp))
            return;

        ApplyGunMode(ent.Owner, ent.Comp);
        UpdateVisuals(ent.Owner, ent.Comp);
    }

    private bool TryInit(EntityUid uid, SwitchableBasicEntityAmmoComponent comp)
    {
        if (comp.Modes.Count == 0)
            return false;

        if (comp.CurrentMode < 0 || comp.CurrentMode >= comp.Modes.Count)
            comp.CurrentMode = 0;

        if (comp.Counts.Count != comp.Modes.Count)
        {
            comp.Counts = new List<int>(comp.Modes.Count);
            for (var i = 0; i < comp.Modes.Count; i++)
                comp.Counts.Add(comp.Modes[i].Capacity);

            Dirty(uid, comp);
        }

        if (comp.NextRecharge.Count != comp.Modes.Count)
        {
            comp.NextRecharge = new List<TimeSpan>(comp.Modes.Count);
            for (var i = 0; i < comp.Modes.Count; i++)
                comp.NextRecharge.Add(_timing.CurTime);

            Dirty(uid, comp);
        }

        return true;
    }

    private void OnTakeAmmo(Entity<SwitchableBasicEntityAmmoComponent> ent, ref TakeAmmoEvent args)
    {
        if (!TryInit(ent.Owner, ent.Comp))
            return;

        var modeIndex = ent.Comp.CurrentMode;
        var mode = ent.Comp.Modes[modeIndex];
        var count = ent.Comp.Counts[modeIndex];

        for (var i = 0; i < args.Shots; i++)
        {
            if (count <= 0)
                break;

            count--;
            var ammoEnt = PredictedSpawnAtPosition(mode.Proto, args.Coordinates);
            args.Ammo.Add((ammoEnt, _gun.EnsureShootable(ammoEnt)));
        }

        if (count == ent.Comp.Counts[modeIndex])
            return;

        ent.Comp.Counts[modeIndex] = count;
        var now = _timing.CurTime;
        if (ent.Comp.NextRecharge[modeIndex] <= now)
            ent.Comp.NextRecharge[modeIndex] = now + TimeSpan.FromSeconds(mode.RechargeCooldown);

        Dirty(ent);
        UpdateVisuals(ent.Owner, ent.Comp);
    }

    private void OnGetAmmoCount(Entity<SwitchableBasicEntityAmmoComponent> ent, ref GetAmmoCountEvent args)
    {
        if (!TryInit(ent.Owner, ent.Comp))
        {
            args.Count = 0;
            args.Capacity = 0;
            return;
        }

        args.Count = ent.Comp.Counts[ent.Comp.CurrentMode];
        args.Capacity = ent.Comp.Modes[ent.Comp.CurrentMode].Capacity;
    }

    private void OnUseInHand(Entity<SwitchableBasicEntityAmmoComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.Modes.Count < 2)
            return;

        args.Handled = true;
        TryCycleMode(ent, args.User);
    }

    private void OnGetVerbs(Entity<SwitchableBasicEntityAmmoComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract || ent.Comp.Modes.Count < 2)
            return;

        var user = args.User;
        for (var i = 0; i < ent.Comp.Modes.Count; i++)
        {
            var index = i;
            var mode = ent.Comp.Modes[i];

            args.Verbs.Add(new Verb
            {
                Priority = 1,
                Category = VerbCategory.SelectType,
                Text = Loc.GetString(mode.Name),
                Disabled = index == ent.Comp.CurrentMode,
                Impact = LogImpact.Low,
                DoContactInteraction = true,
                Act = () => TrySetMode(ent, index, user),
            });
        }
    }

    private void OnExamine(Entity<SwitchableBasicEntityAmmoComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryInit(ent.Owner, ent.Comp))
            return;

        var modeIndex = ent.Comp.CurrentMode;
        var mode = ent.Comp.Modes[modeIndex];
        args.PushMarkup(Loc.GetString("switchable-ammo-examine-mode",
            ("mode", Loc.GetString(mode.Name))));

        if (!ent.Comp.ShowExamineText)
            return;

        if (ent.Comp.Counts[modeIndex] >= mode.Capacity)
        {
            args.PushMarkup(Loc.GetString("recharge-basic-entity-ammo-full"));
            return;
        }

        var timeLeft = ent.Comp.NextRecharge[modeIndex] - _timing.CurTime;
        if (timeLeft < TimeSpan.Zero)
            timeLeft = TimeSpan.Zero;

        args.PushMarkup(Loc.GetString("recharge-basic-entity-ammo-can-recharge",
            ("seconds", Math.Round(timeLeft.TotalSeconds, 1))));
    }

    public bool TryCycleMode(Entity<SwitchableBasicEntityAmmoComponent> ent, EntityUid? user = null)
    {
        if (ent.Comp.Modes.Count < 2)
            return false;

        var index = (ent.Comp.CurrentMode + 1) % ent.Comp.Modes.Count;
        return TrySetMode(ent, index, user);
    }

    public bool TrySetMode(Entity<SwitchableBasicEntityAmmoComponent> ent, int index, EntityUid? user = null)
    {
        if (index < 0 || index >= ent.Comp.Modes.Count || index == ent.Comp.CurrentMode)
            return false;

        if (!TryInit(ent.Owner, ent.Comp))
            return false;

        ent.Comp.CurrentMode = index;
        ApplyGunMode(ent.Owner, ent.Comp);
        Dirty(ent);
        UpdateVisuals(ent.Owner, ent.Comp);

        if (user != null)
        {
            _audio.PlayPredicted(ent.Comp.SwitchSound, ent, user.Value);
            _popup.PopupPredicted(
                Loc.GetString("switchable-ammo-mode-changed",
                    ("mode", Loc.GetString(ent.Comp.Modes[index].Name))),
                ent,
                user.Value);
        }

        return true;
    }

    private void ApplyGunMode(EntityUid uid, SwitchableBasicEntityAmmoComponent comp)
    {
        if (!TryComp<GunComponent>(uid, out var gun) || comp.Modes.Count == 0)
            return;

        var mode = comp.Modes[comp.CurrentMode];
        gun.FireRate = mode.FireRate;
        gun.ProjectileSpeed = mode.ProjectileSpeed;
        gun.SoundGunshot = mode.SoundGunshot;
        gun.SelectedMode = mode.SelectedFireMode;
        gun.AvailableModes = mode.AvailableFireModes;

        DirtyField(uid, gun, nameof(GunComponent.SelectedMode));
        DirtyField(uid, gun, nameof(GunComponent.AvailableModes));
        _gun.RefreshModifiers((uid, gun));
    }

    private void UpdateVisuals(EntityUid uid, SwitchableBasicEntityAmmoComponent comp)
    {
        // State application and replayed shots must both refresh the counter.
        _gun.UpdateAmmoCount(uid, prediction: false);

        if (!TryComp<AppearanceComponent>(uid, out var appearance) || comp.Modes.Count == 0)
            return;

        var modeIndex = Math.Clamp(comp.CurrentMode, 0, comp.Modes.Count - 1);
        var count = comp.Counts.Count > modeIndex ? comp.Counts[modeIndex] : 0;
        var capacity = comp.Modes[modeIndex].Capacity;

        _appearance.SetData(uid, AmmoVisuals.HasAmmo, count != 0, appearance);
        _appearance.SetData(uid, AmmoVisuals.AmmoCount, count, appearance);
        _appearance.SetData(uid, AmmoVisuals.AmmoMax, capacity, appearance);
    }
}
