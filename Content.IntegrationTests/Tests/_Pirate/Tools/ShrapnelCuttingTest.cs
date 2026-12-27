// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Tools.Systems;

namespace Content.IntegrationTests.Tests._Pirate.Tools;

[TestOf(typeof(ToolRefinablSystem))]
public sealed class ShrapnelCuttingTest : InteractionTest
{
    [Test]
    public async Task CuttingSteelStackUsesOneSheet()
    {
        await SpawnTarget("SheetSteel10");
        await InteractUsing(Cut);

        AssertExists();
        var steel = SEntMan.GetComponent<StackComponent>(SEntMan.GetEntity(Target!.Value));
        Assert.That(steel.Count, Is.EqualTo(9));
        Assert.That(ShrapnelCount(), Is.EqualTo(1));
    }

    [Test]
    public async Task CuttingLastSheetGivesOneShrapnel()
    {
        await SpawnTarget("SheetSteel1");
        await InteractUsing(Cut);

        AssertDeleted();
        Assert.That(ShrapnelCount(), Is.EqualTo(1));
    }

    /// <summary>
    /// Total shrapnel in the world, so both a second entity and an oversized stack are noticed.
    /// </summary>
    private int ShrapnelCount()
    {
        var total = 0;
        var query = SEntMan.EntityQueryEnumerator<StackComponent>();
        while (query.MoveNext(out var stack))
        {
            if (stack.StackTypeId == "MetalShrapnel")
                total += stack.Count;
        }

        return total;
    }
}
