// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Net;
using Content.Client._Pirate.Administration;
using NUnit.Framework;
using Robust.Shared.ContentPack;

namespace Content.Tests.Client._Pirate.Administration;

[TestFixture]
public sealed class PirateInstallationTest
{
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
