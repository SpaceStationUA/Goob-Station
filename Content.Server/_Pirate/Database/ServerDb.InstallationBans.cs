// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Network;

namespace Content.Server.Database;

public readonly record struct PirateInstallationReport(Guid? InstallationId, FirstAccountStatus Status, Guid FirstAccountId)
{
    public bool IsValidReply => Status switch
    {
        FirstAccountStatus.Present => FirstAccountId != Guid.Empty,
        FirstAccountStatus.Missing or FirstAccountStatus.Invalid or FirstAccountStatus.ReadError =>
            FirstAccountId == Guid.Empty,
        _ => false, // Only the server can record a timeout.
    };
}

public partial interface IServerDbManager
{
    Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, PirateInstallationReport report, CancellationToken cancel = default);

    Task<bool> HasFrequentIdentityChangesAsync(int connectionId, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, PirateInstallationReport report, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.CheckPirateInstallationAsync(connectionId, userId, report, cancel));
    }

    public Task<bool> HasFrequentIdentityChangesAsync(int connectionId, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.HasFrequentIdentityChangesAsync(connectionId, cancel));
    }
}

public abstract partial class ServerDbBase
{
    public async Task<(Guid? IssuedId, int? BanId)> CheckPirateInstallationAsync(
        int connectionId, NetUserId userId, PirateInstallationReport report, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var context = db.DbContext;
        var connection = await context.ConnectionLog.SingleAsync(c =>
            c.Id == connectionId && c.UserId == userId.UserId && c.Denied == null &&
            c.PirateInstallationHash == null && c.PirateFirstAccountStatus == null, cancel);

        connection.PirateFirstAccountStatus = report.Status;
        if (report.Status == FirstAccountStatus.Timeout)
        {
            connection.Denied = ConnectionDenyReason.PirateInstallationTimeout;
            await context.SaveChangesAsync(cancel);
            return default;
        }

        if (!report.IsValidReply)
            throw new ArgumentException("Invalid installation report.", nameof(report));

        if (report.Status == FirstAccountStatus.Present)
            connection.PirateFirstAccountHash = SHA256.HashData(report.FirstAccountId.ToByteArray());

        // Null is selected by the server when installation checks are disabled.
        if (report.InstallationId is not { } installationId)
        {
            await context.SaveChangesAsync(cancel);
            return default;
        }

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

    public async Task<bool> HasFrequentIdentityChangesAsync(int connectionId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        // Compare binary values directly. EF rewrites Length > 0 to Any(), which SQLite cannot translate for a blob.
        var emptyHwid = Array.Empty<byte>();
        var history = db.DbContext.ConnectionLog.AsNoTracking().Where(c =>
            c.Denied == null && c.PirateFirstAccountStatus == FirstAccountStatus.Present &&
            c.PirateFirstAccountHash != null && c.PirateInstallationHash != null &&
            c.HWId != null && c.HWId.Type == HwidType.Modern && c.HWId.Hwid != emptyHwid);
        var current = await history.SingleOrDefaultAsync(c => c.Id == connectionId, cancel);
        if (current == null)
            return false;

        var since = current.Time.AddHours(-24);
        var recent = history.Where(c =>
            c.UserId == current.UserId && c.ServerId == current.ServerId && c.Id < current.Id &&
            c.Time >= since && c.Time <= current.Time);

        // Reconnecting with the same combination is not a new change.
        var hwid = current.HWId!.Hwid;
        if (await recent.AnyAsync(c => c.HWId!.Hwid == hwid &&
            c.PirateFirstAccountHash == current.PirateFirstAccountHash &&
            c.PirateInstallationHash == current.PirateInstallationHash, cancel))
            return false;

        // Require three real observations with all values pairwise different.
        // Counting distinct columns separately would also flag mixed partial changes.
        var candidates = recent.Where(c => c.HWId!.Hwid != hwid &&
            c.PirateFirstAccountHash != current.PirateFirstAccountHash &&
            c.PirateInstallationHash != current.PirateInstallationHash);

        return await candidates.AnyAsync(a => candidates.Any(b =>
            b.Id < a.Id && b.HWId!.Hwid != a.HWId!.Hwid &&
            b.PirateFirstAccountHash != a.PirateFirstAccountHash &&
            b.PirateInstallationHash != a.PirateInstallationHash), cancel);
    }
}
