// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Net;
using Content.Client._Pirate.Administration;
using Content.Shared.Database;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Tests.Client._Pirate.Administration;

[TestFixture]
public sealed class PirateInstallationTest
{
    private static readonly ResPath LegacyFile = new("/flYi");

    [Test]
    public void FirstVisitReportsMissingAndKeepsTheFirstAccountAcrossSwitches()
    {
        var data = new VirtualWritableDirProvider();
        var first = Guid.NewGuid();
        var other = Guid.NewGuid();
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, first),
            Is.EqualTo((FirstAccountStatus.Missing, Guid.Empty)));
        Assert.That(data.ReadAllText(LegacyFile), Is.EqualTo(first.ToString()));
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, other),
            Is.EqualTo((FirstAccountStatus.Present, first)));
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, first),
            Is.EqualTo((FirstAccountStatus.Present, first)));
        Assert.That(data.ReadAllText(LegacyFile), Is.EqualTo(first.ToString()));
    }

    [Test]
    public void RecognizesExistingAdminInfoFileWithoutRewritingIt()
    {
        var data = new VirtualWritableDirProvider();
        var first = Guid.NewGuid();
        var contents = first.ToString("D").ToUpperInvariant();
        data.WriteAllText(LegacyFile, contents);
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, Guid.NewGuid()),
            Is.EqualTo((FirstAccountStatus.Present, first)));
        Assert.That(data.ReadAllText(LegacyFile), Is.EqualTo(contents));
    }

    [Test]
    public void InvalidFirstAccountIsReportedBeforeRepair()
    {
        var data = new VirtualWritableDirProvider();
        var current = Guid.NewGuid();
        foreach (var contents in new[] { "", "invalid", Guid.Empty.ToString(), Guid.NewGuid() + new string(' ', 4096) })
        {
            data.WriteAllText(LegacyFile, contents);
            Assert.That(PirateInstallationManager.ReadFirstAccount(data, current),
                Is.EqualTo((FirstAccountStatus.Invalid, Guid.Empty)));
            Assert.That(PirateInstallationManager.ReadFirstAccount(data, Guid.NewGuid()),
                Is.EqualTo((FirstAccountStatus.Present, current)));
        }
    }

    [Test]
    public void MissingAccountAndUnreadableFileDoNotInventAnIdentity()
    {
        var data = new VirtualWritableDirProvider();
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, Guid.Empty),
            Is.EqualTo((FirstAccountStatus.Missing, Guid.Empty)));
        Assert.That(data.Exists(LegacyFile), Is.False);

        data.CreateDir(LegacyFile);
        Assert.That(PirateInstallationManager.ReadFirstAccount(data, Guid.NewGuid()),
            Is.EqualTo((FirstAccountStatus.ReadError, Guid.Empty)));
        Assert.That(data.IsDir(LegacyFile), Is.True);
    }

    [Test]
    public void KeepsServerAssignedIdAcrossConnectionsAndRejectsDamagedFiles()
    {
        var data = new VirtualWritableDirProvider();
        var server = new IPEndPoint(IPAddress.Loopback, 1212);
        var id = Guid.NewGuid();
        Assert.That(PirateInstallationManager.Read(data, server), Is.EqualTo(Guid.Empty));

        PirateInstallationManager.Save(data, server, id);
        Assert.That(PirateInstallationManager.Read(data, server), Is.EqualTo(id));

        var file = PirateInstallationManager.GetPath(server);
        foreach (var length in new[] { 0, 15, 17, 4096 })
        {
            data.WriteAllBytes(file, new byte[length]);
            Assert.That(PirateInstallationManager.Read(data, server), Is.EqualTo(Guid.Empty));
        }

        var replacement = Guid.NewGuid();
        PirateInstallationManager.Save(data, server, replacement);
        Assert.That(PirateInstallationManager.Read(data, server), Is.EqualTo(replacement));
    }

    [Test]
    public void SwitchingServersDoesNotDiscloseOrReplaceTheFirstId()
    {
        var data = new VirtualWritableDirProvider();
        var first = new IPEndPoint(IPAddress.Loopback, 1212);
        var second = new IPEndPoint(IPAddress.Loopback, 1213);
        var third = new IPEndPoint(IPAddress.IPv6Loopback, 1212);
        var mapped = new IPEndPoint(IPAddress.Loopback.MapToIPv6(), 1212);
        var id = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        PirateInstallationManager.Save(data, first, id);
        Assert.That(PirateInstallationManager.Read(data, second), Is.EqualTo(Guid.Empty));
        Assert.That(PirateInstallationManager.Read(data, third), Is.EqualTo(Guid.Empty));
        PirateInstallationManager.Save(data, second, secondId);
        Assert.That(PirateInstallationManager.Read(data, first), Is.EqualTo(id));
        Assert.That(PirateInstallationManager.Read(data, mapped), Is.EqualTo(id));
        Assert.That(PirateInstallationManager.Read(data, second), Is.EqualTo(secondId));
    }
}
