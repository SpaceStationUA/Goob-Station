// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Client._Pirate.Administration;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Tests.Client._Pirate.Administration;

[TestFixture]
public sealed class PirateInstallationTest
{
    [Test]
    public void KeepsServerAssignedIdAcrossConnectionsAndRejectsDamagedFiles()
    {
        var data = new VirtualWritableDirProvider();
        var id = Guid.NewGuid();
        Assert.That(PirateInstallationManager.Read(data), Is.EqualTo(Guid.Empty));

        PirateInstallationManager.Save(data, id);
        Assert.That(PirateInstallationManager.Read(data), Is.EqualTo(id));
        Assert.That(PirateInstallationManager.Read(data), Is.EqualTo(id));

        var file = new ResPath("/pirate-installation-id");
        foreach (var length in new[] { 0, 15, 17, 4096 })
        {
            data.WriteAllBytes(file, new byte[length]);
            Assert.That(PirateInstallationManager.Read(data), Is.EqualTo(Guid.Empty));
        }

        var replacement = Guid.NewGuid();
        PirateInstallationManager.Save(data, replacement);
        Assert.That(PirateInstallationManager.Read(data), Is.EqualTo(replacement));
    }
}
