// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Economy;
using Content.Goobstation.Server.Economy;
using Content.Goobstation.Shared.Economy;
using Content.Server._Pirate.Banking;
using Content.Shared._Pirate.Banking;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Banking;

[TestFixture]
public sealed class StationBankingTest
{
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
            var replacement = em.SpawnAttachedTo("PassengerIDCard", map.GridCoords);
            bank.LinkCard((uid, economy), sender, replacement);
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
