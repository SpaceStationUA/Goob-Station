// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Net;
using Content.Shared._Pirate.Administration;
using Content.Shared.Database;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Administration;

public sealed class PirateInstallationManager : IPostInjectInit
{
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    // Keep the original AdminInfoSystem path and text format for existing players.
    private static readonly ResPath FirstAccountFile = new("/flYi");

    // Launcher userdata is shared. Scope IDs to the actual peer, never a name supplied by the server.
    internal static ResPath GetPath(IPEndPoint server)
    {
        var address = server.Address;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return new ResPath($"/pirate-installation-id-{Convert.ToHexString(address.GetAddressBytes())}-{server.Port}");
    }

    void IPostInjectInit.PostInject()
    {
        _net.RegisterNetMessage<MsgPirateInstallation>(OnMessage);
    }

    private void OnMessage(MsgPirateInstallation message)
    {
        if (!_net.IsConnected || message.MsgChannel != _net.ServerChannel)
            return;

        var server = message.MsgChannel.RemoteEndPoint;
        if (message.Id == Guid.Empty)
        {
            var data = _resources.UserData;
            var (status, account) = ReadFirstAccount(data, message.MsgChannel.UserId.UserId);
            _net.ClientSendMessage(new MsgPirateInstallation
            {
                Id = message.AccountOnly ? Guid.Empty : Read(data, server),
                Status = status,
                FirstAccountId = account,
            });
            return;
        }

        Save(_resources.UserData, server, message.Id);
    }

    internal static (FirstAccountStatus Status, Guid Account) ReadFirstAccount(IWritableDirProvider data, Guid current)
    {
        try
        {
            var exists = data.Exists(FirstAccountFile);
            if (exists)
            {
                using TextReader reader = data.OpenText(FirstAccountFile);
                var chars = new char[128];
                var count = reader.ReadBlock(chars, 0, chars.Length);
                if (count < chars.Length && Guid.TryParse(chars.AsSpan(0, count), out var first) && first != Guid.Empty)
                    return (FirstAccountStatus.Present, first);
            }

            // Report the state before repair. Never attribute an absent record to the current account.
            if (current != Guid.Empty)
            {
                using var stream = data.Open(FirstAccountFile, exists ? FileMode.Create : FileMode.CreateNew);
                using var writer = new StreamWriter(stream, EncodingHelpers.UTF8);
                writer.Write(current.ToString());
            }

            return (exists ? FirstAccountStatus.Invalid : FirstAccountStatus.Missing, Guid.Empty);
        }
        catch (Exception)
        {
            return (FirstAccountStatus.ReadError, Guid.Empty);
        }
    }

    internal static void Save(IWritableDirProvider data, IPEndPoint server, Guid id)
    {
        try
        {
            data.WriteAllBytes(GetPath(server), id.ToByteArray());
        }
        catch (Exception)
        {
            // A read-only data directory must not turn a storage error into a ban.
            Logger.GetSawmill("pirate.installation").Warning("Could not save the Pirate installation ID.");
        }
    }

    internal static Guid Read(IWritableDirProvider data, IPEndPoint server)
    {
        try
        {
            var path = GetPath(server);
            if (!data.Exists(path))
                return Guid.Empty;

            using var stream = data.OpenRead(path);
            if (stream.Length != 16)
                return Guid.Empty;

            var bytes = new byte[16];
            stream.ReadExactly(bytes, 0, bytes.Length);
            return new Guid(bytes);
        }
        catch (Exception)
        {
            Logger.GetSawmill("pirate.installation").Warning("Could not read the Pirate installation ID.");
            return Guid.Empty;
        }
    }
}
