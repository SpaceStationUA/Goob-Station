// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Economy;
using Content.Goobstation.Server.Economy;
using Content.Goobstation.Shared.Economy;
using Content.Server._Pirate.Banking;
using Content.Server.CartridgeLoader;
using Content.Shared._Pirate.Banking;
using Content.Shared.Roles;
using Content.Shared.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Access.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Banking;

[TestFixture]
public sealed class StationBankingTest
{
    [Test]
    public async Task PirateJobsHaveFundedDepartmentsAndBankingOnTheirStartingPdas()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var profile = prototypes.Index<PayrollProfilePrototype>("Default");
            var salaries = prototypes.Index<SalaryPrototype>("Salaries");
            var bank = server.System<BankSystem>();
            var loader = server.System<CartridgeLoaderSystem>();

            void Check(string job, string department, int baseSalary, int paycheck)
            {
                var gear = prototypes.Index<JobPrototype>(job).StartingGear!.Value;
                var pdaId = prototypes.Index(gear).Equipment["id"];
                var pda = server.EntMan.SpawnAttachedTo(pdaId.Id, map.GridCoords);
                Assert.That(loader.TryGetProgram<BankCartridgeComponent>(pda, out _), Is.True, job);
                Assert.That(salaries.Salaries[job], Is.EqualTo(baseSalary), job);

                var assigned = bank.GetPayrollDepartment(profile, job);
                Assert.That(assigned?.Id, Is.EqualTo(department), job);
                var weight = profile.JobWeights.TryGetValue(job, out var configured) ? configured : profile.DefaultWeight;
                Assert.That(profile.DepartmentWages[assigned!.Value] * weight, Is.EqualTo(paycheck), job);
            }

            Check("Geneticist", "Science", 470, 75);
            Check("ForensicMantis", "Science", 450, 75);
            Check("AdministrativeAssistant", "Command", 400, 105);
            Check("SecurityInstructor", "Security", 600, 80);
            Check("Chef", "Service", 400, 55);
            Check("Surgeon", "Medical", 470, 75);
            Check("Pilot", "Security", 540, 80);
            Check("WardenHelper", "Security", 540, 80);
            Check("Magistrate", "Command", 810, 105);
            Check("Lawyer", "Legal", 400, 55);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NanoChatUsesTheWalletLedgerAndHonorsCardReplacementAndFreezes()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var uid = em.SpawnAttachedTo(null, map.GridCoords);
            var economy = em.EnsureComponent<StationEconomyComponent>(uid);
            var ledger = server.System<BankCardSystem>();
            var bank = server.System<BankSystem>();

            (BankAccount Account, EntityUid Card) OpenAccount()
            {
                var account = ledger.CreateAccount(startingBalance: 100);
                account.PayrollStation = uid;
                economy.Accounts.Add(account.Number, account);
                var card = em.SpawnAttachedTo("PassengerIDCard", map.GridCoords);
                bank.LinkCard((uid, economy), account, card);
                return (account, card);
            }

            var (sender, original) = OpenAccount();
            var (recipient, recipientCard) = OpenAccount();
            var wallet = em.SpawnAttachedTo("BankCartridge", map.GridCoords);
            var walletComponent = em.GetComponent<BankCartridgeComponent>(wallet);
            walletComponent.AccountId = sender.Number;
            sender.CartridgeUid = em.GetNetEntity(wallet);
            var guest = em.SpawnAttachedTo("GuestPass", map.GridCoords);
            Assert.That(bank.CanLinkCard(sender, guest), Is.False);
            bank.LinkCard((uid, economy), sender, guest);
            Assert.That(sender.Card, Is.EqualTo(original));
            Assert.That(walletComponent.AccountId, Is.EqualTo(sender.Number));

            var minds = server.System<SharedMindSystem>();
            var owner = minds.CreateMind(null).Owner;
            minds.TransferTo(owner, em.SpawnAttachedTo("MobHuman", map.GridCoords));
            sender.Mind = em.GetNetEntity(owner);
            server.System<JobSystem>().MindAddJob(owner, "Geneticist");
            var replacement = em.SpawnAttachedTo("PassengerIDCard", map.GridCoords);
            em.GetComponent<IdCardComponent>(replacement).JobPrototype = "Captain";
            bank.LinkCard((uid, economy), sender, replacement);
            Assert.That(sender.Job?.Id, Is.EqualTo("Geneticist"));
            Assert.That(sender.Department?.Id, Is.EqualTo("Science"));
            Assert.That(bank.TryGetAccount(original, out _, out _), Is.False);
            Assert.That(em.GetComponent<BankCardComponent>(original).AccountId, Is.Null);
            Assert.That(walletComponent.AccountId, Is.Null);
            Assert.That(sender.CartridgeUid, Is.Null);

            ledger.SetArrested(sender.Number, true);
            Assert.That(bank.TryWithdraw((uid, economy), sender, 20, "purchase"), Is.False);
            Assert.That(sender.Balance, Is.EqualTo(100));
            ledger.SetArrested(sender.Number, false);

            var send = new NanoChatMoneySendEvent(replacement, replacement, 1234, 5678, 20);
            em.EventBus.RaiseEvent(EventSource.Local, ref send);
            Assert.That(send.TransferId, Is.Positive);
            Assert.That(ledger.GetBalance(sender.Number), Is.EqualTo(80));
            var accept = new NanoChatMoneyResolveEvent(recipientCard, recipientCard, 5678, send.TransferId, true);
            em.EventBus.RaiseEvent(EventSource.Local, ref accept);
            Assert.That(accept.Resolved, Is.True);
            Assert.That(economy.PendingTransfers, Is.Empty);
            Assert.That(ledger.GetBalance(recipient.Number), Is.EqualTo(120));
            Assert.That(recipient.Transactions[^1].Type, Is.EqualTo(BankTransactionType.Transfer));

            var replay = new NanoChatMoneyResolveEvent(recipientCard, recipientCard, 5678, send.TransferId, true);
            em.EventBus.RaiseEvent(EventSource.Local, ref replay);
            Assert.That(replay.Resolved, Is.False);
            Assert.That(ledger.GetBalance(recipient.Number), Is.EqualTo(120));
        });
        await pair.CleanReturnAsync();
    }
}
