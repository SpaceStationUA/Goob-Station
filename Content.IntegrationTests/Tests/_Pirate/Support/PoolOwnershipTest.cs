// SPDX-License-Identifier: AGPL-3.0-or-later

using TestExecutionContext = NUnit.Framework.Internal.TestExecutionContext;

namespace Content.IntegrationTests.Tests._Pirate.Support;

[TestFixture]
public sealed class PoolOwnershipTest
{
    [Test]
    public async Task PreviousBorrowerCannotDisposeReusedPair()
    {
        await using var pair = await PoolManager.GetServerClient();

        // Reproduce the previous test leaving its await using block after this test acquired the pair.
        using (new TestExecutionContext.IsolatedContext())
        {
            TestExecutionContext.CurrentContext.CurrentTest = new NUnit.Framework.Internal.TestSuite("Previous borrower");
            await ((IAsyncDisposable) pair).DisposeAsync();
        }

        Assert.That(pair.State, Is.EqualTo(PairState.InUse));
        await pair.RunTicksSync(1);
        await pair.CleanReturnAsync();
    }
}
