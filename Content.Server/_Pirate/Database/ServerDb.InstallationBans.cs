// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Network;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, Guid installationId, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, Guid installationId, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.CheckPirateInstallationAsync(connectionId, userId, installationId, cancel));
    }
}

public abstract partial class ServerDbBase
{
    public async Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, Guid installationId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var context = db.DbContext;
        var connection = await context.ConnectionLog.SingleAsync(c =>
            c.Id == connectionId && c.UserId == userId.UserId && c.Denied == null &&
            c.PirateInstallationHash == null, cancel);

        var hash = SHA256.HashData(installationId.ToByteArray());
        var previous = context.ConnectionLog.Where(c => c.Denied == null && c.PirateInstallationHash == hash);
        Guid? issuedId = null;
        int? banId = null;
        if (installationId == Guid.Empty || !await previous.AnyAsync(cancel))
        {
            // Never accept a client-chosen value as a new shared identity.
            issuedId = Guid.NewGuid();
            connection.PirateInstallationHash = SHA256.HashData(issuedId.Value.ToByteArray());
        }
        else
        {
            var flags = await GetBanExemptionCore(db, userId, cancel) ?? ServerBanExemptFlags.None;
            if (flags != ServerBanExemptFlags.None)
                flags |= ServerBanExemptFlags.BlacklistedRange;

            // A single accepted connection before the ban must match its target (if set) and
            // its modern HWID. Never follow IP matches, rejected attempts or other accounts.
            var now = DateTime.UtcNow;
            var matches =
                from prior in previous
                where prior.HWId != null && prior.HWId.Type == HwidType.Modern
                join hardware in context.BanHwid on prior.HWId!.Hwid equals hardware.HWId.Hwid
                where hardware.HWId.Type == HwidType.Modern
                join ban in context.Ban on hardware.BanId equals ban.Id
                where ban.Type == BanType.Server && ban.Unban == null && prior.Time <= ban.BanTime
                    && (ban.ExpirationTime == null || ban.ExpirationTime > now)
                    && (ban.ExemptFlags & flags) == 0
                    && (!ban.Players!.Any() || ban.Players!.Any(p => p.UserId == prior.UserId))
                orderby ban.Id descending
                select (int?) ban.Id;
            banId = await matches.FirstOrDefaultAsync(cancel);
            connection.PirateInstallationHash = hash;
            if (banId is { } id)
            {
                connection.Denied = ConnectionDenyReason.Ban;
                context.ServerBanHit.Add(new ServerBanHit { ConnectionId = connectionId, BanId = id });
            }
        }

        await context.SaveChangesAsync(cancel);
        return (issuedId, banId);
    }
}
