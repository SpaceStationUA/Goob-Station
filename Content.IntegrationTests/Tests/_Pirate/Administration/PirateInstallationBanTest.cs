// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Immutable;
using System.Linq;
using System.Net;
using Content.Client._Pirate.Administration;
using Content.Server.Connection;
using Content.Server.Database;
using Content.Shared.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

[TestFixture]
public sealed class PirateInstallationBanTest
{
    [Test]
    public async Task ClientReturnsTheIdIssuedOverTheNetwork()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var manager = server.ResolveDependency<ConnectionManager>();
        var session = server.ResolveDependency<IPlayerManager>().Sessions.Single();
        var db = server.ResolveDependency<IServerDbManager>();
        var serverId = (await server.ResolveDependency<ServerDbEntryManager>().ServerEntity).Id;
        var data = pair.Client.ResolveDependency<IResourceManager>().UserData;
        var endpoint = pair.Client.ResolveDependency<IClientNetManager>().ServerChannel!.RemoteEndPoint;

        async Task<Guid> Exchange()
        {
            var id = await db.AddConnectionLogAsync(session.UserId, session.Name, IPAddress.Loopback, null, 0.5f, null, serverId);
            Task check = null!;
            await server.WaitPost(() =>
            {
                // Integration channels are always guests. Exercise the logged-in path on the same real channel.
                var channel = session.Channel;
                manager.PrepareInstallationCheck(new NetConnectingArgs(channel.UserData, channel.RemoteEndPoint, LoginType.LoggedIn), id);
                check = manager.CheckInstallationAsync(session, default);
                Assert.That(check.IsCompleted, Is.False);
            });
            await pair.RunTicksSync(10);
            Assert.That(check.IsCompleted, Is.True);
            await check;
            return PirateInstallationManager.Read(data, endpoint);
        }

        var issuedId = await Exchange();
        Assert.That(issuedId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(await Exchange(), Is.EqualTo(issuedId));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyAnAcceptedInstallationObservationCanLinkAnActiveServerBan()
    {
        await using var pair = await PoolManager.GetServerClient();
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite(connection).Options;
        var db = new ServerDbSqlite(() => options, true, pair.Server.ResolveDependency<IConfigurationManager>(),
            true, pair.Server.ResolveDependency<ILogManager>().GetSawmill("db.ops"));
        await using var inspect = new SqliteServerDbContext(options);
        var (testServer, _) = await db.AddOrGetServer("pirate");

        var original = new NetUserId(Guid.NewGuid());
        var other = new NetUserId(Guid.NewGuid());
        var alternate = new NetUserId(Guid.NewGuid());
        var firstHwid = ModernHwid(1);
        var otherHwid = ModernHwid(2);
        var alternateHwid = ModernHwid(3);

        static ImmutableTypedHwid ModernHwid(byte value) =>
            new(Enumerable.Repeat(value, 32).ToImmutableArray(), HwidType.Modern);

        Task<int> Connect(NetUserId user, ImmutableTypedHwid hwid) =>
            db.AddConnectionLogAsync(user, user.ToString(), IPAddress.Loopback, hwid, 0.5f, null, testServer.Id);

        async Task<Guid> Issue(int id, NetUserId user, Guid supplied)
        {
            var result = await db.CheckPirateInstallationAsync(id, user, supplied);
            Assert.That(result.BanId, Is.Null);
            Assert.That(result.IssuedId, Is.Not.Null.And.Not.EqualTo(Guid.Empty).And.Not.EqualTo(supplied));
            return result.IssuedId.Value;
        }

        var first = await Connect(original, firstHwid);
        Assert.ThrowsAsync<InvalidOperationException>(() => db.CheckPirateInstallationAsync(-1, original, Guid.Empty));
        Assert.ThrowsAsync<InvalidOperationException>(() => db.CheckPirateInstallationAsync(first, other, Guid.Empty));
        var installation = await Issue(first, original, Guid.Empty);
        Assert.ThrowsAsync<InvalidOperationException>(() => db.CheckPirateInstallationAsync(first, original, installation));
        var unrelated = await Issue(await Connect(alternate, alternateHwid), alternate, Guid.NewGuid());
        Assert.That(unrelated, Is.Not.EqualTo(installation));

        var firstLog = await inspect.ConnectionLog.SingleAsync(c => c.Id == first);
        Assert.That(firstLog.PirateInstallationHash, Has.Length.EqualTo(32));
        var observed = DateTime.UtcNow.Date.AddDays(-2);
        firstLog.Time = observed;
        await inspect.SaveChangesAsync();

        async Task Accept(NetUserId user, ImmutableTypedHwid hwid)
        {
            var id = await Connect(user, hwid);
            var result = await db.CheckPirateInstallationAsync(id, user, installation);
            Assert.That(result.IssuedId, Is.Null);
            Assert.That(result.BanId, Is.Null);
            var log = await inspect.ConnectionLog.AsNoTracking().SingleAsync(c => c.Id == id);
            Assert.That(log.Denied, Is.Null);
            Assert.That(log.PirateInstallationHash, Is.EqualTo(firstLog.PirateInstallationHash));
        }

        await Accept(other, otherHwid);

        Task<BanDef> Ban(NetUserId user, ImmutableTypedHwid hwid, DateTimeOffset? time = null,
            DateTimeOffset? expires = null, BanType type = BanType.Server) =>
            db.AddBanAsync(new BanDef(null, type, [user], [], [hwid], time ?? DateTimeOffset.UtcNow, expires,
                [], TimeSpan.Zero, "test", NoteSeverity.High, null, null,
                roles: type == BanType.Role ? ImmutableArray.Create(new BanRoleDef("Job", "Captain")) : null));

        // Neither split selectors across bans nor a combination of two different observations may match.
        await Ban(original, otherHwid);
        await Ban(other, firstHwid);
        await Ban(original, new ImmutableTypedHwid(firstHwid.Hwid, HwidType.Legacy));
        await Ban(original, firstHwid, observed.AddMinutes(-1));
        await Ban(original, firstHwid, observed.AddMinutes(1), observed.AddDays(1));
        await Ban(original, firstHwid, type: BanType.Role);
        await db.AddBanAsync(new BanDef(null, BanType.Server, [], [(IPAddress.Loopback, 32)], [],
            DateTimeOffset.UtcNow, null, [], TimeSpan.Zero, "IP only", NoteSeverity.High, null, null));
        await Accept(new NetUserId(Guid.NewGuid()), ModernHwid(4));

        var active = await Ban(original, firstHwid, observed);
        var banCount = await inspect.Ban.CountAsync();
        var attempt = await Connect(alternate, alternateHwid);
        var blocked = await db.CheckPirateInstallationAsync(attempt, alternate, installation);
        Assert.That(blocked.IssuedId, Is.Null);
        Assert.That(blocked.BanId, Is.EqualTo(active.Id));
        var denied = await inspect.ConnectionLog.SingleAsync(c => c.Id == attempt);
        Assert.That(denied.Denied, Is.EqualTo(ConnectionDenyReason.Ban));
        var hit = await inspect.ServerBanHit.SingleAsync();
        Assert.That((hit.ConnectionId, hit.BanId), Is.EqualTo((attempt, active.Id.Value)));
        Assert.That(await inspect.Ban.CountAsync(), Is.EqualTo(banCount));
        Assert.ThrowsAsync<InvalidOperationException>(() => db.CheckPirateInstallationAsync(attempt, alternate, installation));

        // The alternate only had a successful connection on the unrelated installation.
        await db.AddUnbanAsync(new UnbanDef(active.Id.Value, null, DateTimeOffset.UtcNow));
        await Ban(alternate, alternateHwid);
        await Accept(new NetUserId(Guid.NewGuid()), ModernHwid(5));

        var hardwareOnly = await db.AddBanAsync(new BanDef(null, BanType.Server, [], [], [firstHwid],
            DateTimeOffset.UtcNow, null, [], TimeSpan.Zero, "HWID only", NoteSeverity.High, null, null,
            exemptFlags: ServerBanExemptFlags.Datacenter));
        var exempt = new NetUserId(Guid.NewGuid());
        await db.UpdateBanExemption(exempt, ServerBanExemptFlags.Datacenter);
        await Accept(exempt, ModernHwid(6));
        var fresh = new NetUserId(Guid.NewGuid());
        var blockedByHardware = await db.CheckPirateInstallationAsync(await Connect(fresh, ModernHwid(7)), fresh, installation);
        Assert.That(blockedByHardware.BanId, Is.EqualTo(hardwareOnly.Id));
        await pair.CleanReturnAsync();
    }
}
