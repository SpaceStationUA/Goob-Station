// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.FixedPoint;

namespace Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;

public sealed partial class WoundSystem
{
    internal bool TryRestoreCriticalIntegrity(Entity<WoundableComponent> part)
    {
        if (!part.Comp.Thresholds.TryGetValue(WoundableSeverity.Critical, out var criticalIntegrity))
            return false;

        var remaining = criticalIntegrity - part.Comp.WoundableIntegrity;
        if (remaining <= 0)
            return true;

        // Fixation bypasses bleeding and trauma limits only up to the critical threshold.
        // Start with small wounds so unused shares and fractional remainders reach larger wounds.
        var wounds = GetWoundableWounds(part, part.Comp)
            .Where(wound => !wound.Comp.IsScar && wound.Comp.WoundIntegrityDamage > 0
                && CanHealWound(wound, wound.Comp, ignoreBlockers: true))
            .OrderBy(wound => wound.Comp.WoundIntegrityDamage)
            .ToArray();

        if (wounds.Length == 0)
            return false;

        for (var i = 0; i < wounds.Length; i++)
        {
            var wound = wounds[i];
            var share = FixedPoint2.Min(wound.Comp.WoundIntegrityDamage, remaining / (wounds.Length - i));
            if (share <= 0)
                continue;

            ApplyWoundSeverity(wound, -share, wound.Comp, part.Comp);
            remaining -= share;
        }

        UpdateWoundableIntegrity(part, part.Comp);
        CheckWoundableSeverityThresholds(part, part.Comp);
        return part.Comp.WoundableIntegrity >= criticalIntegrity;
    }
}
