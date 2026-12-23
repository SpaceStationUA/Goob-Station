// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Administration;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Administration;

public sealed class PirateInstallationManager : IPostInjectInit
{
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    // Launcher userdata is shared across servers. Never use the account UUID from AdminInfoSystem.
    private static readonly ResPath File = new("/pirate-installation-id");

    void IPostInjectInit.PostInject()
    {
        _net.RegisterNetMessage<MsgPirateInstallation>(OnMessage);
    }

    private void OnMessage(MsgPirateInstallation message)
    {
        if (!_net.IsConnected)
            return;

        if (message.Id == Guid.Empty)
        {
            _net.ClientSendMessage(new MsgPirateInstallation { Id = Read(_resources.UserData) });
            return;
        }

        Save(_resources.UserData, message.Id);
    }

    internal static void Save(IWritableDirProvider data, Guid id)
    {
        try
        {
            data.WriteAllBytes(File, id.ToByteArray());
        }
        catch (Exception)
        {
            // A read-only data directory must not turn a storage error into a ban.
            Logger.GetSawmill("pirate.installation").Warning("Could not save the Pirate installation ID.");
        }
    }

    internal static Guid Read(IWritableDirProvider data)
    {
        try
        {
            if (!data.Exists(File))
                return Guid.Empty;

            using var stream = data.OpenRead(File);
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
