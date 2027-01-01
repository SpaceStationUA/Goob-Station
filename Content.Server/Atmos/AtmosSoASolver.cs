// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using Content.Shared.Atmos;

namespace Content.Server.Atmos;

/// <summary>
/// Fair C# SoA control mirroring Tools/native/atmos-core/solver.blood op-for-op (atmos.native = 3).
/// </summary>
internal static class AtmosSoASolver
{
    private const int GasCount = AtmosSoAFlags.GasCount;
    private const int GasStride = AtmosSoAFlags.GasStride;
    private const uint InvalidSlot = AtmosSoAFlags.InvalidSlot;

    private static float ClampTemp(float t) => MathF.Min(MathF.Max(t, Atmospherics.TCMB), Atmospherics.Tmax);

    private static float TotalMolesAt(float[] moles, int slot)
    {
        return NumericsHelpers.HorizontalAdd(moles.AsSpan(slot * GasStride, GasStride));
    }

    private static float GetHeatCapacity(float[] moles, float[] specificHeats, int slot, bool isSpace)
    {
        if (isSpace && MathF.Abs(TotalMolesAt(moles, slot)) <= 0.00001f)
            return Atmospherics.SpaceHeatCapacity;

        // Match the baseline reduction order before comparing fire thresholds.
        Span<float> capacity = stackalloc float[GasStride];
        NumericsHelpers.Multiply(moles.AsSpan(slot * GasStride, GasStride), specificHeats, capacity);
        return MathF.Max(NumericsHelpers.HorizontalAdd(capacity), Atmospherics.MinimumHeatCapacity);
    }

    private static void ArchiveTile(LindaSoABuffers b, int slot, int fireCount)
    {
        if ((b.TileFlags[slot] & AtmosSoAFlags.TileHasAir) != 0)
        {
            var baseIdx = slot * GasStride;
            for (var g = 0; g < GasStride; g++)
                b.ArchivedMoles[baseIdx + g] = b.Moles[baseIdx + g];
            b.ArchivedTemp[slot] = b.Temp[slot];
        }
        b.ArchivedCycle[slot] = fireCount;
    }

    private static int CompareExchange(LindaSoABuffers b, int s1, int s2)
    {
        if ((b.TileFlags[s1] & AtmosSoAFlags.TileHasAir) == 0 || (b.TileFlags[s2] & AtmosSoAFlags.TileHasAir) == 0)
            return -2;

        var b1 = s1 * GasStride;
        var b2 = s2 * GasStride;
        var molesSum = 0f;
        for (var g = 0; g < GasCount; g++)
        {
            var gm = b.ArchivedMoles[b1 + g];
            var delta = MathF.Abs(gm - b.ArchivedMoles[b2 + g]);
            if (delta > Atmospherics.MinimumMolesDeltaToMove && delta > gm * Atmospherics.MinimumAirRatioToMove)
                return g;
            molesSum += gm;
        }

        if (molesSum > Atmospherics.MinimumMolesDeltaToMove)
        {
            if (MathF.Abs(b.ArchivedTemp[s1] - b.ArchivedTemp[s2]) > Atmospherics.MinimumTemperatureDeltaToSuspend)
                return -1;
        }
        return -2;
    }

    private static bool ConsiderPressureDiff(float[] pressureDiff, byte[] pressureDir, int slot, byte dirBit, float diff)
    {
        var wasNew = pressureDir[slot] == 0 && pressureDiff[slot] == 0f;
        if (diff > pressureDiff[slot])
        {
            pressureDiff[slot] = diff;
            pressureDir[slot] = dirBit;
        }
        return wasNew;
    }

    private static int FindGroupRoot(int[] parent, int id)
    {
        if (id < 0)
            return -1;
        var cur = id;
        while (parent[cur] != cur)
            cur = parent[cur];
        var c2 = id;
        while (c2 != cur)
        {
            var next = parent[c2];
            parent[c2] = cur;
            c2 = next;
        }
        return cur;
    }

    private static void TemperatureShare(LindaSoABuffers b, int recv, int sharer, float coeff)
    {
        var rf = b.TileFlags[recv];
        var sf = b.TileFlags[sharer];
        if ((rf & AtmosSoAFlags.TileHasAir) == 0 || (sf & AtmosSoAFlags.TileHasAir) == 0)
            return;

        var tempDelta = b.ArchivedTemp[recv] - b.ArchivedTemp[sharer];
        if (MathF.Abs(tempDelta) > Atmospherics.MinimumTemperatureDeltaToConsider)
        {
            // Baseline Archive() creates a mutable GasMixture via new GasMixture(tile.Air), so AirArchived.Immutable is false.
            var hc = GetHeatCapacity(b.ArchivedMoles, b.SpecificHeats, recv, false);
            var shc = GetHeatCapacity(b.ArchivedMoles, b.SpecificHeats, sharer, false);
            if (shc > Atmospherics.MinimumHeatCapacity && hc > Atmospherics.MinimumHeatCapacity)
            {
                var heat = coeff * tempDelta * (hc * shc / (hc + shc));
                if ((rf & AtmosSoAFlags.TileImmutable) == 0)
                    b.Temp[recv] = ClampTemp(MathF.Abs(MathF.Max(b.Temp[recv] - heat / hc, Atmospherics.TCMB)));
                if ((sf & AtmosSoAFlags.TileImmutable) == 0)
                    b.Temp[sharer] = ClampTemp(MathF.Abs(MathF.Max(b.Temp[sharer] + heat / shc, Atmospherics.TCMB)));
            }
        }
    }

    private static float ShareTiles(LindaSoABuffers b, int recv, int sharer, int adjTurfs)
    {
        var rf = b.TileFlags[recv];
        var sf = b.TileFlags[sharer];
        if ((rf & AtmosSoAFlags.TileHasAir) == 0 || (sf & AtmosSoAFlags.TileHasAir) == 0)
            return 0f;

        var archTr = b.ArchivedTemp[recv];
        var archTs = b.ArchivedTemp[sharer];
        var tempDelta = archTr - archTs;
        var absTempDelta = MathF.Abs(tempDelta);

        var oldHc = 0f;
        var oldShc = 0f;
        if (absTempDelta > Atmospherics.MinimumTemperatureDeltaToConsider)
        {
            oldHc = GetHeatCapacity(b.Moles, b.SpecificHeats, recv, (rf & AtmosSoAFlags.TileImmutable) != 0);
            oldShc = GetHeatCapacity(b.Moles, b.SpecificHeats, sharer, (sf & AtmosSoAFlags.TileImmutable) != 0);
        }

        var hcToSharer = 0f;
        var hcSharerToThis = 0f;
        var movedMoles = 0f;
        var absMovedMoles = 0f;
        var denom = (float)(adjTurfs + 1);
        var rb = recv * GasStride;
        var sb = sharer * GasStride;
        var rImm = (rf & AtmosSoAFlags.TileImmutable) != 0;
        var sImm = (sf & AtmosSoAFlags.TileImmutable) != 0;

        for (var g = 0; g < GasCount; g++)
        {
            var rv = b.Moles[rb + g];
            var sv = b.Moles[sb + g];
            var delta = (rv - sv) / denom;
            if (!(MathF.Abs(delta) >= Atmospherics.GasMinMoles))
                continue;
            if (absTempDelta > Atmospherics.MinimumTemperatureDeltaToConsider)
            {
                var ghc = delta * b.SpecificHeats[g];
                if (delta > 0f)
                    hcToSharer += ghc;
                else
                    hcSharerToThis -= ghc;
            }
            if (!rImm)
                b.Moles[rb + g] = rv - delta;
            if (!sImm)
                b.Moles[sb + g] = sv + delta;
            movedMoles += delta;
            absMovedMoles += MathF.Abs(delta);
        }

        b.LastShare[recv] = absMovedMoles;

        if (absTempDelta > Atmospherics.MinimumTemperatureDeltaToConsider)
        {
            var newHc = oldHc + hcSharerToThis - hcToSharer;
            var newShc = oldShc + hcToSharer - hcSharerToThis;
            if (!rImm && newHc > Atmospherics.MinimumHeatCapacity)
                b.Temp[recv] = ClampTemp(((oldHc * b.Temp[recv]) - (hcToSharer * archTr) + (hcSharerToThis * archTs)) / newHc);
            if (!sImm && newShc > Atmospherics.MinimumHeatCapacity)
                b.Temp[sharer] = ClampTemp(((oldShc * b.Temp[sharer]) - (hcSharerToThis * archTs) + (hcToSharer * archTr)) / newShc);
            if (MathF.Abs(oldShc) > Atmospherics.MinimumHeatCapacity)
            {
                if (MathF.Abs(newShc / oldShc - 1f) < 0.1f)
                    TemperatureShare(b, recv, sharer, Atmospherics.OpenHeatTransferCoefficient);
            }
        }

        if (!(tempDelta > Atmospherics.MinimumTemperatureToMove) && !(MathF.Abs(movedMoles) > Atmospherics.MinimumMolesDeltaToMove))
            return 0f;

        var rm = TotalMolesAt(b.Moles, recv);
        var sm = TotalMolesAt(b.Moles, sharer);
        return (archTr * (rm + movedMoles)) - (archTs * (sm - movedMoles)) * Atmospherics.R / b.Vol[recv];
    }

    public static void DeltaPressure(DeltaPressureSoABuffers b, int entryCount)
    {
        var pressures = b.TilePressures;
        var entries = b.Entries;
        var outCands = b.OutCandidates;
        var outCount = 0;

        for (var i = 0; i < entryCount; i++)
        {
            ref readonly var e = ref entries[i];
            var p0 = e.T0 != InvalidSlot ? pressures[e.T0] : 0f;
            var p1 = e.T1 != InvalidSlot ? pressures[e.T1] : 0f;
            var p2 = e.T2 != InvalidSlot ? pressures[e.T2] : 0f;
            var p3 = e.T3 != InvalidSlot ? pressures[e.T3] : 0f;

            if (e.NoAirWhenBlocked == 0)
            {
                var cp = e.CenterSlot != InvalidSlot ? pressures[e.CenterSlot] : 0f;
                var blk = e.AirBlockedDir;
                if ((blk & 1) == 0) p0 = cp;
                if ((blk & 2) == 0) p1 = cp;
                if ((blk & 4) == 0) p2 = cp;
                if ((blk & 8) == 0) p3 = cp;
            }

            var maxP = MathF.Max(MathF.Max(p0, p2), MathF.Max(p1, p3));
            var maxD = MathF.Max(MathF.Abs(p0 - p1), MathF.Abs(p2 - p3));
            if (maxP > e.MinPressure || maxD > e.MinPressureDelta || e.IsTakingDamage != 0)
            {
                outCands[outCount++] = new RawDeltaPressureOut
                {
                    EntityIndex = e.EntityIndex,
                    MaxPressure = maxP,
                    MaxDelta = maxD,
                };
            }
        }

        b.OutCount[0] = (uint)outCount;
    }

    private static bool TileCanReact(LindaSoABuffers b, int reactionCount, int slot)
    {
        var t = b.Temp[slot];
        var hc = GetHeatCapacity(b.Moles, b.SpecificHeats, slot, (b.TileFlags[slot] & AtmosSoAFlags.TileImmutable) != 0);
        var energy = t * hc;
        var baseIdx = slot * GasStride;

        for (var r = 0; r < reactionCount; r++)
        {
            ref readonly var hdr = ref b.Reactions[r];
            if (energy < hdr.MinEnergy || t < hdr.MinTemp || t > hdr.MaxTemp)
                continue;
            var rb = r * GasStride;
            var ok = true;
            for (var g = 0; g < GasCount; g++)
            {
                if (b.Moles[baseIdx + g] < b.ReactionMinReqs[rb + g])
                {
                    ok = false;
                    break;
                }
            }
            if (ok)
                return true;
        }
        return false;
    }

    public static void LindaStep(
        LindaSoABuffers b,
        int tileCount,
        int activeCount,
        int groupCount,
        int maxGroups,
        int reactionCount,
        int fireCount,
        bool useMonstermos,
        bool useExcited,
        bool useSupercond)
    {
        if (activeCount == 0)
        {
            b.OutCounts[0] = 0;
            b.OutCounts[1] = 0;
            b.OutCounts[2] = 0;
            b.OutCounts[3] = 0;
            return;
        }

        var nextGroup = groupCount;
        var reactCount = 0;
        var newGroups = 0u;
        var hpCount = 0u;

        for (var idx = 0; idx < activeCount; idx++)
        {
            var slotU = b.ActiveSlots[idx];
            var slot = (int)slotU;
            var tf = b.TileFlags[slot];

            if ((tf & AtmosSoAFlags.TileHasAir) == 0)
            {
                b.TileFlags[slot] = (byte)((tf & ~AtmosSoAFlags.TileExcited) | AtmosSoAFlags.TileDeactivated);
                continue;
            }

            if (b.ArchivedCycle[slot] < fireCount)
            {
                ArchiveTile(b, slot, fireCount);
                tf |= AtmosSoAFlags.TileModified;
                b.TileFlags[slot] = tf;
            }

            b.CurrentCycle[slot] = fireCount;
            var ab = b.AdjBits[slot];
            var adjLen = 0;
            for (var d = 0; d < 4; d++)
            {
                if ((ab & (1 << d)) != 0)
                    adjLen++;
            }

            for (var d = 0; d < 4; d++)
            {
                var bit = (byte)(1 << d);
                if ((ab & bit) == 0)
                    continue;
                var enemyU = b.AdjSlots[slot * 4 + d];
                if (enemyU == InvalidSlot)
                    continue;
                var enemy = (int)enemyU;
                var ef = b.TileFlags[enemy];
                if ((ef & AtmosSoAFlags.TileHasAir) == 0 || fireCount <= b.CurrentCycle[enemy])
                    continue;

                ArchiveTile(b, enemy, fireCount);
                ef |= AtmosSoAFlags.TileModified;
                b.TileFlags[enemy] = ef;

                var shouldShare = false;
                var tRoot = useExcited ? FindGroupRoot(b.GroupParent, b.GroupId[slot]) : -1;
                var eRoot = useExcited ? FindGroupRoot(b.GroupParent, b.GroupId[enemy]) : -1;

                if (useExcited && tRoot >= 0 && eRoot >= 0)
                {
                    if (tRoot != eRoot)
                    {
                        var s1 = b.GroupSize[tRoot];
                        var s2 = b.GroupSize[eRoot];
                        var winner = s1 > s2 ? tRoot : eRoot;
                        var loser = s1 > s2 ? eRoot : tRoot;
                        b.GroupParent[loser] = winner;
                        b.GroupSize[winner] = s1 + s2;
                        b.GroupFlags[loser] |= AtmosSoAFlags.GroupMerged;
                        b.GroupFlags[winner] |= AtmosSoAFlags.GroupResetCooldowns;
                    }
                    shouldShare = true;
                }
                else if (CompareExchange(b, slot, enemy) != -2)
                {
                    if ((ef & AtmosSoAFlags.TileExcited) == 0)
                    {
                        b.AdjBits[slot] |= (byte)(bit << 4);
                        ef |= AtmosSoAFlags.TileExcited | AtmosSoAFlags.TileActivated | AtmosSoAFlags.TileModified;
                        b.TileFlags[enemy] = ef;
                    }
                    if (useExcited)
                    {
                        int grp;
                        if (tRoot >= 0)
                            grp = tRoot;
                        else if (eRoot >= 0)
                            grp = eRoot;
                        else if (nextGroup < maxGroups)
                        {
                            grp = nextGroup++;
                            newGroups++;
                            b.GroupParent[grp] = grp;
                            b.GroupSize[grp] = 0;
                            b.GroupFlags[grp] = AtmosSoAFlags.GroupResetCooldowns;
                        }
                        else
                        {
                            grp = -1;
                        }

                        if (grp >= 0)
                        {
                            var added = 0;
                            if (tRoot < 0)
                            {
                                b.GroupId[slot] = grp;
                                added++;
                            }
                            if (eRoot < 0)
                            {
                                b.GroupId[enemy] = grp;
                                added++;
                            }
                            b.GroupSize[grp] += added;
                            b.GroupFlags[grp] |= AtmosSoAFlags.GroupResetCooldowns;
                        }
                    }
                    shouldShare = true;
                }

                if (shouldShare)
                {
                    var diff = ShareTiles(b, slot, enemy, adjLen);
                    b.TileFlags[slot] |= AtmosSoAFlags.TileModified;
                    b.TileFlags[enemy] |= AtmosSoAFlags.TileModified;

                    if (!useMonstermos)
                    {
                        if (diff >= 0f)
                        {
                            if (ConsiderPressureDiff(b.PressureDiff, b.PressureDir, slot, bit, diff))
                                hpCount++;
                        }
                        else
                        {
                            var oppBit = (byte)(1 << (d ^ 1));
                            if (ConsiderPressureDiff(b.PressureDiff, b.PressureDir, enemy, oppBit, -diff))
                                hpCount++;
                        }
                    }

                    if (useExcited)
                    {
                        var curGrp = FindGroupRoot(b.GroupParent, b.GroupId[slot]);
                        if (curGrp >= 0)
                        {
                            var ls = b.LastShare[slot];
                            if (ls > Atmospherics.MinimumAirToSuspend)
                                b.GroupFlags[curGrp] |= AtmosSoAFlags.GroupResetCooldowns;
                            else if (ls > Atmospherics.MinimumMolesDeltaToMove)
                                b.GroupFlags[curGrp] |= AtmosSoAFlags.GroupResetDismantle;
                        }
                    }
                }
            }

            if (reactionCount > 0 && TileCanReact(b, reactionCount, slot))
            {
                b.TileFlags[slot] |= AtmosSoAFlags.TileNeedsReact | AtmosSoAFlags.TileModified;
                b.OutReactTiles[reactCount++] = slotU;
            }

            tf = (byte)(b.TileFlags[slot] | AtmosSoAFlags.TileModified);
            var keep = useSupercond && b.Temp[slot] > Atmospherics.MinimumTemperatureStartSuperConduction;
            if (useExcited && FindGroupRoot(b.GroupParent, b.GroupId[slot]) < 0 && !keep)
                tf = (byte)((tf & ~AtmosSoAFlags.TileExcited) | AtmosSoAFlags.TileDeactivated);
            b.TileFlags[slot] = tf;
        }

        var modified = 0u;
        for (var i = 0; i < tileCount; i++)
        {
            if ((b.TileFlags[i] & AtmosSoAFlags.TileModified) != 0)
                modified++;
        }

        b.OutCounts[0] = modified;
        b.OutCounts[1] = (uint)reactCount;
        b.OutCounts[2] = newGroups;
        b.OutCounts[3] = hpCount;
    }

    private static bool GtLog2(int k, int n) => k >= 31 || (1L << k) > n;

    private static uint EqNeighbor(MonstermosSoABuffers b, int slot, int dirIdx)
    {
        var bit = (byte)(1 << dirIdx);
        if ((b.AdjBits[slot] & bit) == 0)
            return InvalidSlot;
        var nb = b.AdjSlots[slot * 4 + dirIdx];
        if (nb == InvalidSlot)
            return InvalidSlot;
        var opp = dirIdx ^ 1;
        if ((b.AdjBits[nb] & (1 << opp)) == 0 || b.AdjSlots[nb * 4 + opp] != (uint)slot)
            return InvalidSlot;
        return nb;
    }

    private static int DirBitToIdx(byte dirBit) => dirBit switch
    {
        1 => 0,
        2 => 1,
        4 => 2,
        _ => 3,
    };

    private static void AdjustEqMovement(MonstermosSoABuffers b, int t1, int t2, int dirIdx, float amount)
    {
        b.TransferDirs[t1 * 4 + dirIdx] += amount;
        b.TransferDirs[t2 * 4 + (dirIdx ^ 1)] -= amount;
    }

    private static void SiftDown(uint[] sortIdx, float[] moleDelta, int root, int end)
    {
        while (root * 2 + 1 < end)
        {
            var child = root * 2 + 1;
            var swap = root;
            var swapVal = moleDelta[sortIdx[swap]];
            var cVal = moleDelta[sortIdx[child]];
            if (cVal > swapVal)
            {
                swap = child;
                swapVal = cVal;
            }
            if (child + 1 < end && moleDelta[sortIdx[child + 1]] > swapVal)
                swap = child + 1;
            if (swap == root)
                return;
            (sortIdx[root], sortIdx[swap]) = (sortIdx[swap], sortIdx[root]);
            root = swap;
        }
    }

    private static void HeapsortByDelta(uint[] sortIdx, float[] moleDelta, int n)
    {
        if (n < 2)
            return;
        for (var start = n / 2 - 1; start >= 0; start--)
            SiftDown(sortIdx, moleDelta, start, n);
        for (var end = n - 1; end > 0; end--)
        {
            (sortIdx[0], sortIdx[end]) = (sortIdx[end], sortIdx[0]);
            SiftDown(sortIdx, moleDelta, 0, end);
        }
    }

    private static void TransferMolesInplace(MonstermosSoABuffers b, int src, int dst, float amount)
    {
        var sf = b.TileFlags[src];
        var df = b.TileFlags[dst];
        var sImm = (sf & AtmosSoAFlags.TileImmutable) != 0;
        var dImm = (df & AtmosSoAFlags.TileImmutable) != 0;
        var tm = TotalMolesAt(b.Moles, src);
        if (tm <= 0f)
            return;
        var ratio = amount / tm;
        if (ratio <= 0f)
            return;
        if (ratio > 1f)
            ratio = 1f;

        var sb = src * GasStride;
        var db = dst * GasStride;
        var srcT = b.Temp[src];
        var dstT = b.Temp[dst];
        var mixTemp = !dImm && MathF.Abs(dstT - srcT) > Atmospherics.MinimumTemperatureDeltaToConsider;
        var dstHc = mixTemp ? GetHeatCapacity(b.Moles, b.SpecificHeats, dst, dImm) : 0f;
        var remHc = 0f;

        for (var g = 0; g < GasStride; g++)
        {
            var cur = b.Moles[sb + g];
            var rem = cur * ratio;
            if (!sImm)
            {
                var left = cur - rem;
                if (left < Atmospherics.GasMinMoles || !float.IsFinite(left))
                    left = 0f;
                b.Moles[sb + g] = left;
            }
            if (rem < Atmospherics.GasMinMoles || !float.IsFinite(rem))
                rem = 0f;
            if (mixTemp && g < GasCount)
                remHc += rem * b.SpecificHeats[g];
            if (!dImm)
                b.Moles[db + g] += rem;
        }

        if (mixTemp)
        {
            var giverHc = MathF.Max(remHc, Atmospherics.MinimumHeatCapacity);
            var combinedHc = dstHc + giverHc;
            if (combinedHc > Atmospherics.MinimumHeatCapacity)
                b.Temp[dst] = ClampTemp((srcT * giverHc + dstT * dstHc) / combinedHc);
        }
    }

    private static void FinalizeTile(MonstermosSoABuffers b, int slot, int depth, int maxDepth)
    {
        if (depth >= maxDepth)
            return;

        Span<float> dirs = stackalloc float[4];
        var hasAny = false;
        for (var i = 0; i < 4; i++)
        {
            var amt = b.TransferDirs[slot * 4 + i];
            dirs[i] = amt;
            if (amt != 0f)
            {
                b.TransferDirs[slot * 4 + i] = 0f;
                hasAny = true;
            }
        }

        if (!hasAny || (b.TileFlags[slot] & AtmosSoAFlags.TileHasAir) == 0)
            return;

        var ab = b.AdjBits[slot];
        for (var d = 0; d < 4; d++)
        {
            var bit = (byte)(1 << d);
            var amt = dirs[d];
            if ((ab & bit) == 0 || amt <= 0f)
                continue;
            var nbU = b.AdjSlots[slot * 4 + d];
            if (nbU == InvalidSlot)
                continue;
            var nb = (int)nbU;
            if ((b.TileFlags[nb] & AtmosSoAFlags.TileHasAir) == 0)
                continue;

            if (TotalMolesAt(b.Moles, slot) < amt)
            {
                for (var nd = 0; nd < 4; nd++)
                {
                    if (dirs[nd] < 0f && (ab & (1 << nd)) != 0)
                    {
                        var nnb = b.AdjSlots[slot * 4 + nd];
                        if (nnb != InvalidSlot)
                            FinalizeTile(b, (int)nnb, depth + 1, maxDepth);
                    }
                }
            }

            b.TransferDirs[nb * 4 + (d ^ 1)] = 0f;
            TransferMolesInplace(b, slot, nb, amt);
            b.TileFlags[slot] |= AtmosSoAFlags.TileModified;
            b.TileFlags[nb] |= AtmosSoAFlags.TileModified;
            ConsiderPressureDiff(b.PressureDiff, b.PressureDir, slot, bit, amt);
        }
    }

    public static void EqualizeZone(MonstermosSoABuffers b, int tc)
    {
        if (tc == 0)
        {
            b.OutCounts[0] = 0;
            b.OutCounts[1] = 0;
            return;
        }

        var totalMoles = 0f;
        for (var i = 0; i < tc; i++)
        {
            var tm = TotalMolesAt(b.Moles, i);
            b.MoleDelta[i] = tm;
            totalMoles += tm;
            b.TransferDirs[i * 4 + 0] = 0f;
            b.TransferDirs[i * 4 + 1] = 0f;
            b.TransferDirs[i * 4 + 2] = 0f;
            b.TransferDirs[i * 4 + 3] = 0f;
            b.FastDone[i] = 0;
            b.SlowCycle[i] = 0;
            b.CurDir[i] = 0;
            b.CurAmt[i] = 0f;
            b.SortIdx[i] = (uint)i;
            b.PressureDiff[i] = 0f;
            b.PressureDir[i] = 0;
        }

        var avgMoles = totalMoles / tc;
        var giverLen = 0;
        var takerLen = 0;
        for (var i = 0; i < tc; i++)
        {
            var d = b.MoleDelta[i] - avgMoles;
            b.MoleDelta[i] = d;
            if (d > 0f)
                b.GiverBuf[giverLen++] = (uint)i;
            else
                b.TakerBuf[takerLen++] = (uint)i;
        }

        var didSort = false;
        if (GtLog2(giverLen, tc) && GtLog2(takerLen, tc))
        {
            didSort = true;
            HeapsortByDelta(b.SortIdx, b.MoleDelta, tc);
            for (var i = 0; i < tc; i++)
            {
                var slot = (int)b.SortIdx[i];
                b.FastDone[slot] = 1;
                var d = b.MoleDelta[slot];
                if (!(d > 0f))
                    continue;
                byte eligibleMask = 0;
                var eligibleCnt = 0;
                for (var dirIdx = 0; dirIdx < 4; dirIdx++)
                {
                    var nbU = EqNeighbor(b, slot, dirIdx);
                    if (nbU == InvalidSlot || b.FastDone[nbU] != 0)
                        continue;
                    eligibleMask |= (byte)(1 << dirIdx);
                    eligibleCnt++;
                }
                if (eligibleCnt <= 0)
                    continue;
                var moveAmt = d / eligibleCnt;
                for (var dirIdx = 0; dirIdx < 4; dirIdx++)
                {
                    if ((eligibleMask & (1 << dirIdx)) == 0)
                        continue;
                    var nb = (int)b.AdjSlots[slot * 4 + dirIdx];
                    AdjustEqMovement(b, slot, nb, dirIdx, moveAmt);
                    b.MoleDelta[slot] -= moveAmt;
                    b.MoleDelta[nb] += moveAmt;
                }
            }

            giverLen = 0;
            takerLen = 0;
            for (var i = 0; i < tc; i++)
            {
                var slot = b.SortIdx[i];
                if (b.MoleDelta[slot] > 0f)
                    b.GiverBuf[giverLen++] = slot;
                else
                    b.TakerBuf[takerLen++] = slot;
            }
        }

        var slowGen = 0;
        if (giverLen < takerLen)
        {
            for (var j = 0; j < giverLen; j++)
            {
                var giver = (int)b.GiverBuf[j];
                b.CurDir[giver] = 0;
                b.CurAmt[giver] = 0f;
                slowGen++;
                var qLen = 0;
                b.QueueBuf[qLen++] = (uint)giver;
                b.SlowCycle[giver] = slowGen;
                for (var qi = 0; qi < qLen && b.MoleDelta[giver] > 0f; qi++)
                {
                    var cur = (int)b.QueueBuf[qi];
                    for (var k = 0; k < 4 && b.MoleDelta[giver] > 0f; k++)
                    {
                        var nbU = EqNeighbor(b, cur, k);
                        if (nbU == InvalidSlot || b.SlowCycle[nbU] == slowGen)
                            continue;
                        var nb = (int)nbU;
                        b.QueueBuf[qLen++] = nbU;
                        b.SlowCycle[nb] = slowGen;
                        b.CurDir[nb] = (byte)(1 << (k ^ 1));
                        b.CurAmt[nb] = 0f;
                        if (b.MoleDelta[nb] < 0f)
                        {
                            if (-b.MoleDelta[nb] > b.MoleDelta[giver])
                            {
                                b.CurAmt[nb] -= b.MoleDelta[giver];
                                b.MoleDelta[nb] += b.MoleDelta[giver];
                                b.MoleDelta[giver] = 0f;
                            }
                            else
                            {
                                b.CurAmt[nb] += b.MoleDelta[nb];
                                b.MoleDelta[giver] += b.MoleDelta[nb];
                                b.MoleDelta[nb] = 0f;
                            }
                        }
                    }
                }
                for (var back = qLen - 1; back >= 0; back--)
                {
                    var t = (int)b.QueueBuf[back];
                    var db = b.CurDir[t];
                    var amt = b.CurAmt[t];
                    if (db == 0 || amt == 0f)
                        continue;
                    var dirIdx = DirBitToIdx(db);
                    var nbU = EqNeighbor(b, t, dirIdx);
                    if (nbU != InvalidSlot)
                    {
                        AdjustEqMovement(b, t, (int)nbU, dirIdx, amt);
                        b.CurAmt[nbU] += amt;
                    }
                    b.CurAmt[t] = 0f;
                }
            }
        }
        else
        {
            for (var j = 0; j < takerLen; j++)
            {
                var taker = (int)b.TakerBuf[j];
                b.CurDir[taker] = 0;
                b.CurAmt[taker] = 0f;
                slowGen++;
                var qLen = 0;
                b.QueueBuf[qLen++] = (uint)taker;
                b.SlowCycle[taker] = slowGen;
                for (var qi = 0; qi < qLen && b.MoleDelta[taker] < 0f; qi++)
                {
                    var cur = (int)b.QueueBuf[qi];
                    for (var k = 0; k < 4 && b.MoleDelta[taker] < 0f; k++)
                    {
                        var nbU = EqNeighbor(b, cur, k);
                        if (nbU == InvalidSlot || b.AdjBits[nbU] == 0 || b.SlowCycle[nbU] == slowGen)
                            continue;
                        var nb = (int)nbU;
                        b.QueueBuf[qLen++] = nbU;
                        b.SlowCycle[nb] = slowGen;
                        b.CurDir[nb] = (byte)(1 << (k ^ 1));
                        b.CurAmt[nb] = 0f;
                        if (b.MoleDelta[nb] > 0f)
                        {
                            if (b.MoleDelta[nb] > -b.MoleDelta[taker])
                            {
                                b.CurAmt[nb] -= b.MoleDelta[taker];
                                b.MoleDelta[nb] += b.MoleDelta[taker];
                                b.MoleDelta[taker] = 0f;
                            }
                            else
                            {
                                b.CurAmt[nb] += b.MoleDelta[nb];
                                b.MoleDelta[taker] += b.MoleDelta[nb];
                                b.MoleDelta[nb] = 0f;
                            }
                        }
                    }
                }
                for (var back = qLen - 1; back >= 0; back--)
                {
                    var t = (int)b.QueueBuf[back];
                    var db = b.CurDir[t];
                    var amt = b.CurAmt[t];
                    if (db == 0 || amt == 0f)
                        continue;
                    var dirIdx = DirBitToIdx(db);
                    var nbU = EqNeighbor(b, t, dirIdx);
                    if (nbU != InvalidSlot)
                    {
                        AdjustEqMovement(b, t, (int)nbU, dirIdx, amt);
                        b.CurAmt[nbU] += amt;
                    }
                    b.CurAmt[t] = 0f;
                }
            }
        }

        for (var i = 0; i < tc; i++)
            FinalizeTile(b, didSort ? (int)b.SortIdx[i] : i, 0, tc + 4);

        var modified = 0u;
        var hp = 0u;
        for (var i = 0; i < tc; i++)
        {
            if ((b.TileFlags[i] & AtmosSoAFlags.TileModified) != 0)
                modified++;
            if (b.PressureDir[i] != 0)
                hp++;
        }
        b.OutCounts[0] = modified;
        b.OutCounts[1] = hp;
    }
}
