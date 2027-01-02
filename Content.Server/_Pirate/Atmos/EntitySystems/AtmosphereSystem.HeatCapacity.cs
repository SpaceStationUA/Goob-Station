// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Content.Shared.Atmos;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float CalculateGasHeatCapacity(float[] moles, float[] specificHeats)
    {
        // The 256-bit numerics mode uses a different summation order.
        if (moles.Length != 16 || specificHeats.Length != 16 ||
            NumericsHelpers.Vector256Enabled || !Vector128.IsHardwareAccelerated)
            return CalculateGeneralHeatCapacity(moles, specificHeats);

        // Keep NumericsHelpers.HorizontalAdd128's lane order, including the two padding gases.
        var gas = MemoryMarshal.Cast<float, Vector128<float>>(moles.AsSpan());
        var heat = MemoryMarshal.Cast<float, Vector128<float>>(specificHeats.AsSpan());
        var sum = Vector128<float>.Zero + gas[0] * heat[0];
        sum += gas[1] * heat[1];
        sum += gas[2] * heat[2];
        sum += gas[3] * heat[3];
        var pairs = Vector128.Shuffle(sum, Vector128.Create(1, 0, 3, 2)) + sum;
        return MathF.Max(pairs.GetElement(2) + pairs.GetElement(0), Atmospherics.MinimumHeatCapacity);
    }

    private static float CalculateGeneralHeatCapacity(float[] moles, float[] specificHeats)
    {
        Span<float> tmp = stackalloc float[moles.Length];
        NumericsHelpers.Multiply(moles, specificHeats, tmp);
        return MathF.Max(NumericsHelpers.HorizontalAdd(tmp), Atmospherics.MinimumHeatCapacity);
    }
}
