// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Systems;
using Content.Shared.Administration;
using NUnit.Framework;

namespace Content.Tests._Pirate.Administration;

[TestFixture]
public sealed class AHelpGuideTest
{
    [TestCase(true, "Шептик", "Бот", false, true)]
    [TestCase(true, "Шептик", "Бот", true, true)]
    [TestCase(true, "Шептик", "Адміністратор", false, false)]
    [TestCase(true, "Адміністратор", "Бот", false, false)]
    [TestCase(false, "Шептик", "Бот", false, false)]
    public void IdentifiesGuideByWebhookSenderAndRole(bool webhook, string name, string role, bool userOnly, bool expected)
    {
        var message = new SharedBwoinkSystem.BwoinkTextMessage(default, default, "Шептик");
        var parameters = new BwoinkParams(message, default, null, name, null, userOnly, !userOnly, webhook, role);

        Assert.That(BwoinkSystem.IsGuideReply(parameters), Is.EqualTo(expected));
    }

    [Test]
    public void GuideCannotTriggerOrAnswerAnSos()
    {
        var sos = new BwoinkSystem.DiscordRelayedData { Receivers = false };
        var received = new BwoinkSystem.DiscordRelayedData { Receivers = true };
        var guide = new BwoinkSystem.DiscordRelayedData { IsGuideReply = true };

        Assert.That(BwoinkSystem.NeedsOnCall([guide]), Is.Null);
        Assert.That(BwoinkSystem.NeedsOnCall([guide, guide with { Receivers = true }]), Is.Null);
        Assert.That(BwoinkSystem.NeedsOnCall([sos, guide with { Receivers = true }]), Is.True);
        Assert.That(BwoinkSystem.NeedsOnCall([guide, sos]), Is.True);
        Assert.That(BwoinkSystem.NeedsOnCall([sos, received, guide]), Is.False);
    }
}
