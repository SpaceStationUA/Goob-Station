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
        await FindEntity("MetalShrapnel1");
    }
}
