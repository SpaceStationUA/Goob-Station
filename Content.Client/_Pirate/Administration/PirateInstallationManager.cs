// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Net;
using Content.Shared._Pirate.Administration;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Administration;

public sealed class PirateInstallationManager : IPostInjectInit
{
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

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
            _net.ClientSendMessage(new MsgPirateInstallation { Id = Read(_resources.UserData, server) });
            return;
        }

        Save(_resources.UserData, server, message.Id);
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
