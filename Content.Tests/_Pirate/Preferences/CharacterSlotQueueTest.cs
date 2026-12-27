// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Server.Preferences.Managers;
using Content.Shared.Preferences;
using Lidgren.Network;
using NUnit.Framework;
using Robust.Shared.Network;

namespace Content.Tests._Pirate.Preferences;

[TestFixture]
public sealed class CharacterSlotQueueTest
{
    [Test]
    public void SlotOperationsShareOneOrderedNetworkChannel()
    {
        NetMessage[] operations = [new MsgUpdateCharacter(), new MsgSelectCharacter(), new MsgDeleteCharacter()];

        foreach (var message in operations)
        {
            Assert.That(message.DeliveryMethod, Is.EqualTo(NetDeliveryMethod.ReliableOrdered), message.GetType().Name);
            Assert.That(message.SequenceChannel, Is.EqualTo(operations[0].SequenceChannel), message.GetType().Name);
        }
    }

    [Test]
    public async Task SaveBeforeSelectionAndDeletionOnlyBlocksTheSamePlayer()
    {
        var queue = new CharacterSlotQueue();
        var user = new NetUserId(Guid.NewGuid());
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();

        var save = queue.RunAsync(user, () => saved.Task);
        var select = queue.RunAsync(user, () =>
        {
            calls.Add("select");
            return Task.CompletedTask;
        });
        var delete = queue.RunAsync(user, () =>
        {
            calls.Add("delete");
            return Task.CompletedTask;
        });
        var other = queue.RunAsync(new NetUserId(Guid.NewGuid()), () => Task.CompletedTask);

        Assert.That(other.IsCompletedSuccessfully, Is.True);
        Assert.That(calls, Is.Empty);
        saved.SetResult();
        await Task.WhenAll(save, select, delete).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(calls, Is.EqualTo(new[] { "select", "delete" }));
    }

    [Test]
    public async Task FailureReachesCallerAndReleasesNextOperation()
    {
        var queue = new CharacterSlotQueue();
        var user = new NetUserId(Guid.NewGuid());
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = queue.RunAsync(user, () => pending.Task);
        var reload = queue.RunAsync(user, () => Task.CompletedTask);
        var error = new InvalidOperationException();

        pending.SetException(error);
        await reload.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(() => save), Is.SameAs(error));
    }
}
