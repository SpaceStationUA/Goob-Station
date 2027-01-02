// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests._Pirate.Atmos;

[TestFixture]
public sealed class GasHeatCapacityTest
{
    [TestCase(14)]
    [TestCase(16)]
    [TestCase(20)]
    public void MatchesMultiplyThenHorizontalAdd(int length)
    {
        var random = new Random(417);
        var moles = new float[length];
        var heats = new float[length];
        var products = new float[length];

        for (var row = 0; row < 512; row++)
        {
            for (var i = 0; i < length; i++)
            {
                moles[i] = row % 7 == 0 ? 0f : MathF.ScaleB(random.NextSingle(), random.Next(-25, 15));
                heats[i] = random.NextSingle() * 300f;
            }

            NumericsHelpers.Multiply(moles, heats, products);
            var expected = MathF.Max(NumericsHelpers.HorizontalAdd(products), Atmospherics.MinimumHeatCapacity);
            var actual = AtmosphereSystem.CalculateGasHeatCapacity(moles, heats);
            Assert.That(BitConverter.SingleToInt32Bits(actual), Is.EqualTo(BitConverter.SingleToInt32Bits(expected)),
                $"Different result for row {row} of length {length}");
        }
    }

    [Test]
    public void RejectsMismatchedLengths()
    {
        Assert.Throws<ArgumentException>(() =>
            AtmosphereSystem.CalculateGasHeatCapacity(new float[16], new float[15]));
    }
}
