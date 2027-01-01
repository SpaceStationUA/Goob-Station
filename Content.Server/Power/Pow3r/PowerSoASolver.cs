// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
namespace Content.Server.Power.Pow3r;

/// <summary>
/// Fair C# SoA control solver matching Tools/native/power-core/solver.blood operation-for-operation.
/// Used for power.native = 3 A/B comparison against the Blood native kernel (power.native = 2).
/// </summary>
internal static class PowerSoASolver
{
    public static int Tick(PowerSoA soa, float frameTime)
    {
        if (!(frameTime > 0f) || !float.IsFinite(frameTime))
            return -1;

        var loadDesired = soa.LoadDesired;
        var loadReceiving = soa.LoadReceiving;
        var loadFlags = soa.LoadFlags;
        var loadPrevRecv = soa.LoadPrevRecv;
        var aliveLoads = soa.AliveLoads;
        var aliveLoadsCount = soa.AliveLoadsCount;

        var supplies = soa.Supplies;
        var aliveSupplies = soa.AliveSupplies;
        var aliveSuppliesCount = soa.AliveSuppliesCount;

        var batteries = soa.Batteries;
        var batPrevSupply = soa.BatPrevSupply;
        var aliveBatteries = soa.AliveBatteries;
        var aliveBatteriesCount = soa.AliveBatteriesCount;

        var netStats = soa.NetStats;
        var activeNets = soa.ActiveNets;
        var activeNetsCount = soa.ActiveNetsCount;
        var csrLoads = soa.CsrLoads;
        var csrBatLoads = soa.CsrBatLoads;
        var csrSupplies = soa.CsrSupplies;
        var csrBatSupplies = soa.CsrBatSupplies;

        var outChangedLoads = soa.OutChangedLoads;
        var outChangedBatSup = soa.OutChangedBatSupply;
        var outCounts = soa.OutCounts;

        // Pass 1: Save previous values and clear unpaused loads/supplies.
        for (var i = 0; i < aliveLoadsCount; i++)
        {
            var slot = (int)aliveLoads[i];
            loadPrevRecv[slot] = loadReceiving[slot];
            if ((loadFlags[slot] & PowerSoAFlags.LoadPaused) == 0)
                loadReceiving[slot] = 0f;
        }

        for (var i = 0; i < aliveSuppliesCount; i++)
        {
            var slot = (int)aliveSupplies[i];
            ref var s = ref supplies[slot];
            if ((s.Flags & PowerSoAFlags.SupplyPaused) == 0)
            {
                s.CurrentSupply = 0f;
                s.RampTarget = 0f;
            }
        }

        for (var i = 0; i < aliveBatteriesCount; i++)
        {
            var slot = (int)aliveBatteries[i];
            batPrevSupply[slot] = batteries[slot].CurrentSupply;
        }

        // Pass 2: Solve active networks in exact GroupedNets layer order.
        const byte clearMarksMask = unchecked((byte)~(PowerSoAFlags.BatSupMarked | PowerSoAFlags.BatLoadMarked));

        for (var n = 0; n < activeNetsCount; n++)
        {
            ref readonly var net = ref activeNets[n];
            var lStart = (int)net.LoadStart;
            var lEnd = lStart + (int)net.LoadLen;
            var blStart = (int)net.BatLoadStart;
            var blEnd = blStart + (int)net.BatLoadLen;
            var sStart = (int)net.SupStart;
            var sEnd = sStart + (int)net.SupLen;
            var bsStart = (int)net.BatSupStart;
            var bsEnd = bsStart + (int)net.BatSupLen;

            // 2.1 Loads demand.
            var demand = 0f;
            for (var j = lStart; j < lEnd; j++)
            {
                var slot = (int)csrLoads[j];
                var flags = loadFlags[slot];
                if ((flags & PowerSoAFlags.LoadEnabled) == 0 || (flags & PowerSoAFlags.LoadPaused) != 0)
                    continue;
                demand += loadDesired[slot];
            }

            // 2.2 Charging battery demand.
            for (var j = blStart; j < blEnd; j++)
            {
                var slot = (int)csrBatLoads[j];
                ref var b = ref batteries[slot];
                if ((b.Flags & PowerSoAFlags.BatEnabled) == 0
                    || (b.Flags & PowerSoAFlags.BatCanCharge) == 0
                    || (b.Flags & PowerSoAFlags.BatPaused) != 0)
                    continue;

                var batterySpace = Math.Max(0f, (b.Capacity - b.CurrentStorage) * (1f / b.Efficiency));
                var scaledSpace = batterySpace / frameTime;
                var chargeRate = b.MaxChargeRate + b.LoadingNetworkDemand / b.Efficiency;
                b.DesiredPower = Math.Min(chargeRate, scaledSpace);
                demand += b.DesiredPower;
            }

            // 2.3 Normal supplies.
            var totalSupply = 0f;
            var totalMaxSupply = 0f;
            for (var j = sStart; j < sEnd; j++)
            {
                var slot = (int)csrSupplies[j];
                ref var s = ref supplies[slot];
                if ((s.Flags & PowerSoAFlags.SupplyEnabled) == 0 || (s.Flags & PowerSoAFlags.SupplyPaused) != 0)
                    continue;

                var rampMax = s.RampPosition + s.RampTolerance;
                var effectiveSupply = Math.Min(rampMax, s.MaxSupply);
                s.AvailableSupply = effectiveSupply;
                totalSupply += effectiveSupply;
                totalMaxSupply += s.MaxSupply;
            }

            var unmet = Math.Max(0f, demand - totalSupply);

            // 2.4 Supplying batteries.
            var totalBatterySupply = 0f;
            var totalMaxBatterySupply = 0f;
            if (unmet > 0f)
            {
                for (var j = bsStart; j < bsEnd; j++)
                {
                    var slot = (int)csrBatSupplies[j];
                    ref var b = ref batteries[slot];
                    if ((b.Flags & PowerSoAFlags.BatEnabled) == 0
                        || (b.Flags & PowerSoAFlags.BatCanDischarge) == 0
                        || (b.Flags & PowerSoAFlags.BatPaused) != 0)
                        continue;

                    var scaledSpace = b.CurrentStorage / frameTime;
                    var supplyCap = Math.Min(b.MaxSupply, b.RampPosition + b.RampTolerance);
                    var supplyAndPassthrough = supplyCap + b.CurrentReceiving * b.Efficiency;
                    b.AvailableSupply = Math.Min(scaledSpace, supplyAndPassthrough);
                    b.LoadingNetworkDemand = unmet;
                    b.MaxEffectiveSupply = Math.Min(b.CurrentStorage / frameTime, b.MaxSupply + b.CurrentReceiving * b.Efficiency);
                    totalBatterySupply += b.AvailableSupply;
                    totalMaxBatterySupply += b.MaxEffectiveSupply;
                }
            }

            var combinedSupply = totalSupply + totalBatterySupply;
            var combinedMaxSupply = totalMaxSupply + totalMaxBatterySupply;
            netStats[(int)net.NetSlot] = new RawNetworkStats
            {
                LastCombinedLoad = demand,
                LastCombinedSupply = combinedSupply,
                LastCombinedMaxSupply = combinedMaxSupply,
            };

            var met = Math.Min(demand, combinedSupply);
            if (met == 0f)
                continue;

            var supplyRatio = met / demand;

            // 2.5 Distribute to loads.
            for (var j = lStart; j < lEnd; j++)
            {
                var slot = (int)csrLoads[j];
                var flags = loadFlags[slot];
                var desired = loadDesired[slot];
                if ((flags & PowerSoAFlags.LoadEnabled) == 0 || desired == 0f || (flags & PowerSoAFlags.LoadPaused) != 0)
                    continue;
                loadReceiving[slot] = desired * supplyRatio;
            }

            // 2.6 Distribute to charging batteries.
            for (var j = blStart; j < blEnd; j++)
            {
                var slot = (int)csrBatLoads[j];
                ref var b = ref batteries[slot];
                if ((b.Flags & PowerSoAFlags.BatEnabled) == 0
                    || b.DesiredPower == 0f
                    || (b.Flags & PowerSoAFlags.BatPaused) != 0
                    || (b.Flags & PowerSoAFlags.BatCanCharge) == 0)
                    continue;

                b.Flags |= PowerSoAFlags.BatLoadMarked;
                b.CurrentReceiving = b.DesiredPower * supplyRatio;
                b.CurrentStorage = MathF.Min(b.CurrentStorage + frameTime * b.CurrentReceiving * b.Efficiency, b.Capacity);
            }

            // 2.7 Apply load to supplies.
            var metSupply = Math.Min(demand, totalSupply);
            if (metSupply > 0f)
            {
                var relSup = metSupply / totalSupply;
                var targetRelSup = Math.Min(demand, totalMaxSupply) / totalMaxSupply;
                for (var j = sStart; j < sEnd; j++)
                {
                    var slot = (int)csrSupplies[j];
                    ref var s = ref supplies[slot];
                    if ((s.Flags & PowerSoAFlags.SupplyEnabled) == 0 || (s.Flags & PowerSoAFlags.SupplyPaused) != 0)
                        continue;

                    s.CurrentSupply = s.AvailableSupply * relSup;
                    s.RampTarget = s.MaxSupply * targetRelSup;
                }
            }

            if (unmet <= 0f || totalMaxBatterySupply <= 0f)
                continue;

            // 2.8 Apply load to supplying batteries.
            var relBat = Math.Min(unmet, totalBatterySupply) / totalBatterySupply;
            var relTargetBat = Math.Min(unmet, totalMaxBatterySupply) / totalMaxBatterySupply;
            for (var j = bsStart; j < bsEnd; j++)
            {
                var slot = (int)csrBatSupplies[j];
                ref var b = ref batteries[slot];
                if ((b.Flags & PowerSoAFlags.BatEnabled) == 0
                    || (b.Flags & PowerSoAFlags.BatPaused) != 0
                    || (b.Flags & PowerSoAFlags.BatCanDischarge) == 0)
                    continue;

                b.Flags |= PowerSoAFlags.BatSupMarked;
                b.CurrentSupply = b.AvailableSupply * relBat;
                b.CurrentStorage = MathF.Max(0f, b.CurrentStorage - frameTime * b.CurrentSupply);
                b.RampTarget = b.MaxEffectiveSupply * relTargetBat - b.CurrentReceiving * b.Efficiency;
            }
        }

        // Pass 3: ClearBatteries + UpdateRampPositions + compact dirty ID lists.
        var changedBatCount = 0;
        for (var i = 0; i < aliveBatteriesCount; i++)
        {
            var slotU32 = aliveBatteries[i];
            var slot = (int)slotU32;
            ref var b = ref batteries[slot];
            if ((b.Flags & PowerSoAFlags.BatPaused) == 0)
            {
                if ((b.Flags & PowerSoAFlags.BatSupMarked) == 0)
                {
                    b.CurrentSupply = 0f;
                    b.RampTarget = 0f;
                    b.LoadingNetworkDemand = 0f;
                }
                if ((b.Flags & PowerSoAFlags.BatLoadMarked) == 0)
                {
                    b.CurrentReceiving = 0f;
                }
                b.Flags &= clearMarksMask;

                if ((b.Flags & PowerSoAFlags.BatEnabled) == 0)
                {
                    b.RampPosition = 0f;
                }
                else
                {
                    var rampDev = b.RampTarget - b.RampPosition;
                    if (Math.Abs(rampDev) > 0.001f)
                    {
                        var newPos = rampDev > 0f
                            ? Math.Min(b.RampTarget, b.RampPosition + b.RampRate * frameTime)
                            : Math.Max(b.RampTarget, b.RampPosition - b.RampRate * frameTime);
                        b.RampPosition = Math.Clamp(newPos, 0f, b.MaxSupply);
                    }
                    else
                    {
                        b.RampPosition = b.RampTarget;
                    }
                }
            }

            if (b.CurrentSupply != batPrevSupply[slot])
                outChangedBatSup[changedBatCount++] = slotU32;
        }

        var hasCachedPow = false;
        var cachedScaling = 0f;
        var cachedPow = 1f;
        for (var i = 0; i < aliveSuppliesCount; i++)
        {
            var slot = (int)aliveSupplies[i];
            ref var s = ref supplies[slot];
            if ((s.Flags & PowerSoAFlags.SupplyPaused) != 0)
                continue;

            if ((s.Flags & PowerSoAFlags.SupplyEnabled) == 0)
            {
                s.RampPosition = 0f;
                continue;
            }

            var rampDev = s.RampTarget - s.RampPosition;
            if (Math.Abs(rampDev) > 0.001f)
            {
                float scale;
                if (hasCachedPow && s.RampScaling == cachedScaling)
                {
                    scale = cachedPow;
                }
                else
                {
                    scale = MathF.Pow(s.RampScaling, frameTime);
                    hasCachedPow = true;
                    cachedScaling = s.RampScaling;
                    cachedPow = scale;
                }

                var newPos = rampDev > 0f
                    ? Math.Min(s.RampTarget, s.RampPosition * scale + s.RampRate * frameTime)
                    : Math.Max(s.RampTarget, s.RampPosition / scale - s.RampRate * frameTime);
                s.RampPosition = Math.Clamp(newPos, 0f, s.MaxSupply);
            }
            else
            {
                s.RampPosition = s.RampTarget;
            }
        }

        var changedLoadCount = 0;
        for (var i = 0; i < aliveLoadsCount; i++)
        {
            var slotU32 = aliveLoads[i];
            var slot = (int)slotU32;
            if (loadReceiving[slot] != loadPrevRecv[slot])
                outChangedLoads[changedLoadCount++] = slotU32;
        }

        outCounts[0] = (uint)changedLoadCount;
        outCounts[1] = (uint)changedBatCount;
        return 0;
    }
}
