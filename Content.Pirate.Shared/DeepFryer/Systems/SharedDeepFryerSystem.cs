// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

using Robust.Shared.Prototypes;

using Content.Shared.Audio;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Pirate.Shared.DeepFryer.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.DeepFryer.Systems;

public abstract partial class SharedDeepFryerSystem : EntitySystem
{
    [Dependency] protected SharedSolutionContainerSystem _solution = default!;
    [Dependency] protected IGameTiming _timing = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSound = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;

    public static readonly ProtoId<ItemSizePrototype> Ginormous = "Ginormous";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DeepFryerComponent, StorageCloseAttemptEvent>(OnTryClose);
        SubscribeLocalEvent<DeepFryerComponent, StorageAfterCloseEvent>(OnClose);
        SubscribeLocalEvent<DeepFryerComponent, StorageAfterOpenEvent>(OnOpen);
        SubscribeLocalEvent<DeepFryerComponent, PowerChangedEvent>(OnPowerChanged);

        SubscribeLocalEvent<ActiveDeepFryerComponent, ComponentStartup>(OnActivated);
        SubscribeLocalEvent<ActiveDeepFryerComponent, ComponentShutdown>(OnDeactivated);
    }

    private void OnOpen(Entity<DeepFryerComponent> ent, ref StorageAfterOpenEvent args)
    {
        _appearance.SetData(ent.Owner, DeepFryerVisuals.Open, true);
        _appearance.SetData(ent.Owner, DeepFryerVisuals.BigFrying, false);
        Deactivate(ent);
    }

    private void OnClose(Entity<DeepFryerComponent> ent, ref StorageAfterCloseEvent args)
    {
        _appearance.SetData(ent.Owner, DeepFryerVisuals.Open, false);
        TryActivate(ent);
    }

    private void OnTryClose(Entity<DeepFryerComponent> ent, ref StorageCloseAttemptEvent args)
    {
        if (!_solution.TryGetSolution(ent.Owner,
                ent.Comp.FryerSolutionContainer,
                out _,
                out var deepFryerSolution)
            || deepFryerSolution.Volume <= 100f)
        {
            args.Cancelled = true;
            if (args.User is { } user)
                _popup.PopupEntity(Loc.GetString("deep-fryer-not-enough-liquid"), ent.Owner, user);
            return;
        }

        if (!_power.IsPowered(ent.Owner))
        {
            args.Cancelled = true;
            if (args.User is { } user)
                _popup.PopupEntity(Loc.GetString("deep-fryer-no-power"), ent.Owner, user);
            return;
        }

        ent.Comp.LastUser = args.User;
    }

    private void OnPowerChanged(Entity<DeepFryerComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            Deactivate(ent);
        // doesn't automatically turn back on when repowered
    }

    private void OnActivated(Entity<ActiveDeepFryerComponent> ent, ref ComponentStartup args)
    {
        _ambientSound.SetAmbience(ent.Owner, true);
    }

    private void OnDeactivated(Entity<ActiveDeepFryerComponent> ent, ref ComponentShutdown args)
    {
        _ambientSound.SetAmbience(ent.Owner, false);
    }

    #region Helper Methods
    private void TryActivate(Entity<DeepFryerComponent> ent)
    {
        if (!_power.IsPowered(ent.Owner))
            return;

        EnsureComp<ActiveDeepFryerComponent>(ent);
        _audio.Stop(ent.Comp.Sound);
        ent.Comp.Sound = _audio.PlayPredicted(ent.Comp.StartSound, ent.Owner, ent.Owner)?.Entity;
        ent.Comp.FryFinishTime = _timing.CurTime + ent.Comp.TimeToDeepFry;

        if (!TryComp<EntityStorageComponent>(ent.Owner, out var entStorage))
            return;

        _appearance.SetData(ent.Owner, DeepFryerVisuals.BigFrying, false);
        foreach (var entity in entStorage.Contents.ContainedEntities)
        {
            if (!TryComp<ItemComponent>(entity, out var item) || item.Size == Ginormous)
            {
                _appearance.SetData(ent.Owner, DeepFryerVisuals.BigFrying, true);
                return;
            }
        }
    }

    protected void Deactivate(Entity<DeepFryerComponent> ent)
    {
        ent.Comp.LastUser = null;

        if (!RemComp<ActiveDeepFryerComponent>(ent))
            return;

        _audio.Stop(ent.Comp.Sound);
        ent.Comp.Sound = _audio.PlayPredicted(ent.Comp.FinishSound, ent.Owner, ent.Owner)?.Entity;
        ent.Comp.FryFinishTime = TimeSpan.Zero;

        if (_solution.TryGetSolution(ent.Owner,
            ent.Comp.FryerSolutionContainer,
            out var solution))
        {
            _solution.SetTemperature(solution.Value, 293.7f); // Reset the temp when its opened
        }
    }

    #endregion
}
