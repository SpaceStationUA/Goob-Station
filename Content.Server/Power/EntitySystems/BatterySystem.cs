// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Content.Server._White.Blocking;
using Content.Server.Cargo.Systems;
using Content.Server.Emp;
using Content.Server.Power.Components;
using Content.Shared.Cargo;
using Content.Shared.Emp; // Goobstation
using Content.Shared.Examine;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Rejuvenate;
using JetBrains.Annotations;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Power.EntitySystems;

public sealed class BatterySystem : SharedBatterySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!; // WD EDIT

    private readonly record struct SyncBatteryEntry(
        EntityUid Uid,
        PowerNetworkBatteryComponent NetBat,
        BatteryComponent Bat);

    private readonly List<SyncBatteryEntry> _syncBatteries = new(256);
    private bool _syncListDirty = true;
    internal int BatteryTopologyVersion;

    private EntityQuery<EmpDisabledComponent> _disabledQuery; // Goobstation
    private bool _fastSync;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PowerNetworkBatteryComponent, RejuvenateEvent>(OnNetBatteryRejuvenate);
        SubscribeLocalEvent<BatteryComponent, ComponentShutdown>(OnBatteryShutdown);
        SubscribeLocalEvent<NetworkBatteryPreSync>(PreSync);
        SubscribeLocalEvent<NetworkBatteryPostSync>(PostSync);
        Subs.CVar(_cfg, PowerNativeCVars.PowerNative, OnPowerNativeChanged, true);

        _disabledQuery = GetEntityQuery<EmpDisabledComponent>(); // Goobstation
    }

    private void OnPowerNativeChanged(int val)
    {
        _fastSync = val is 2 or 3;
        if (!_fastSync)
        {
            _syncBatteries.Clear();
            _syncListDirty = true;
        }
    }

    internal void MarkSyncListDirty()
    {
        _syncListDirty = true;
    }

    private void OnBatteryShutdown(Entity<BatteryComponent> ent, ref ComponentShutdown args)
    {
        _syncListDirty = true;
        BatteryTopologyVersion++;

        // Pirate: losing the internal battery removes the receiver from the per-tick battery pass.
        if (TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver))
            receiver.NetworkLoad.MarkDirty();
    }

    private void EnsureSyncList()
    {
        if (!_syncListDirty)
            return;

        _syncBatteries.Clear();
        var enumerator = AllEntityQuery<PowerNetworkBatteryComponent, BatteryComponent>();
        while (enumerator.MoveNext(out var uid, out var netBat, out var bat))
        {
            _syncBatteries.Add(new SyncBatteryEntry(uid, netBat, bat));
        }
        _syncListDirty = false;
    }

    protected override void OnStartup(Entity<BatteryComponent> ent, ref ComponentStartup args)
    {
        _syncListDirty = true;
        BatteryTopologyVersion++;

        // Debug assert to prevent anyone from killing their networking performance by dirtying a battery's charge every single tick.
        // This checks for components that interact with the power network, have a charge rate that ramps up over time and therefore
        // have to set the charge in an update loop instead of using a <see cref="RefreshChargeRateEvent"/> subscription.
        // This is usually the case for APCs, SMES, battery powered turrets or similar.
        // For those entities you should disable net sync for the battery in your prototype, using
        /// <code>
        /// - type: Battery
        ///   netSync: false
        /// </code>
        /// This disables networking and prediction for this battery.
        if (!ent.Comp.NetSyncEnabled)
            return;

        DebugTools.Assert(!HasComp<ApcPowerReceiverBatteryComponent>(ent), $"{ToPrettyString(ent.Owner)} has a predicted battery connected to the power net. Disable net sync!");
        DebugTools.Assert(!HasComp<PowerNetworkBatteryComponent>(ent), $"{ToPrettyString(ent.Owner)} has a predicted battery connected to the power net. Disable net sync!");
        DebugTools.Assert(!HasComp<PowerConsumerComponent>(ent), $"{ToPrettyString(ent.Owner)} has a predicted battery connected to the power net. Disable net sync!");
    }


    private void OnNetBatteryRejuvenate(Entity<PowerNetworkBatteryComponent> ent, ref RejuvenateEvent args)
    {
        ent.Comp.NetworkBattery.CurrentStorage = ent.Comp.NetworkBattery.Capacity;
    }

    private void PreSync(NetworkBatteryPreSync ev)
    {
        // Ignoring entity pausing. If the entity was paused, neither component's data should have been changed.
        if (_fastSync)
        {
            EnsureSyncList();
            var curTime = _timing.CurTime;
            var entries = CollectionsMarshal.AsSpan(_syncBatteries);
            for (var i = 0; i < entries.Length; i++)
            {
                ref readonly var entry = ref entries[i];
                var netBat = entry.NetBat;
                var bat = entry.Bat;
                var currentCharge = bat.ChargeRate == 0f
                    ? Math.Clamp(bat.LastCharge, 0f, bat.MaxCharge)
                    : Math.Clamp(bat.LastCharge + (float)((curTime - bat.LastUpdate).TotalSeconds * bat.ChargeRate), 0f, bat.MaxCharge);
                DebugTools.Assert(currentCharge <= bat.MaxCharge && currentCharge >= 0);
                netBat.NetworkBattery.Capacity = bat.MaxCharge;
                netBat.NetworkBattery.CurrentStorage = currentCharge;
            }
            return;
        }

        var enumerator = AllEntityQuery<PowerNetworkBatteryComponent, BatteryComponent>();
        while (enumerator.MoveNext(out var uid, out var netBat, out var bat))
        {
            var currentCharge = GetCharge((uid, bat));
            DebugTools.Assert(currentCharge <= bat.MaxCharge && currentCharge >= 0);
            netBat.NetworkBattery.Capacity = bat.MaxCharge;
            netBat.NetworkBattery.CurrentStorage = currentCharge;
        }
    }

    private void PostSync(NetworkBatteryPostSync ev)
    {
        // Ignoring entity pausing. If the entity was paused, neither component's data should have been changed.
        if (_fastSync)
        {
            EnsureSyncList();
            var entries = CollectionsMarshal.AsSpan(_syncBatteries);
            for (var i = 0; i < entries.Length; i++)
            {
                ref readonly var entry = ref entries[i];
                var netBat = entry.NetBat;
                var bat = entry.Bat;
                var target = netBat.NetworkBattery.CurrentStorage;
                if (bat.ChargeRate == 0f && Math.Clamp(target, 0f, bat.MaxCharge) == Math.Clamp(bat.LastCharge, 0f, bat.MaxCharge))
                    continue;
                SetCharge((entry.Uid, bat), target);
            }
            return;
        }

        var enumerator = AllEntityQuery<PowerNetworkBatteryComponent, BatteryComponent>();
        while (enumerator.MoveNext(out var uid, out var netBat, out var bat))
        {
            SetCharge((uid, bat), netBat.NetworkBattery.CurrentStorage);
        }
    }
}
