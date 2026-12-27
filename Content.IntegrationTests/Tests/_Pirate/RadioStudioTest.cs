// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using Content.Goobstation.Common.CCVar;
using Content.Goobstation.Server.VoiceChat;
using Content.Goobstation.Shared.VoiceChat;
using Content.Packaging._Pirate;
using Content.Pirate.Client.Radio;
using Content.Pirate.Server.Radio;
using Content.Server._Pirate.StationRadio.Systems;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class RadioStudioTest
{
    [Test]
    public async Task StudioLibraryContainsOggResources()
    {
        await using var pair = await PoolManager.GetServerClient();
        var resources = pair.Server.ResolveDependency<IResourceManager>();
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(RadioStudioTrack.Library, Is.Not.Empty);
            Span<byte> header = stackalloc byte[4];
            foreach (var (url, track) in RadioStudioTrack.Library)
            {
                Assert.That(url, Does.StartWith("library/"));
                using var file = resources.ContentFileRead(track.ResourcePath);
                file.ReadExactly(header);
                Assert.That(header.SequenceEqual("OggS"u8), Is.True, track.ResourcePath);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void FeedIsSingleUseAndRejectsPartialAudio()
    {
        var feed = new RadioStudioFeed("test");
        var packet = new byte[RadioStudioFeed.LaneBytes];
        Assert.That(feed.Push(packet), Is.False);
        Assert.That(feed.TryClaim(), Is.True);
        Assert.That(feed.TryClaim(), Is.False);
        Assert.That(feed.Push(packet.AsSpan(1)), Is.False);
        Assert.That(feed.Push(packet), Is.True);
        packet[0] = 1;
        Assert.That(feed.TryRead(out var copy), Is.True);
        Assert.That(copy![0], Is.Zero);
        for (byte i = 0; i < 15; i++)
        {
            packet[0] = i;
            Assert.That(feed.Push(packet), Is.True);
        }
        Assert.That(feed.TryRead(out var first), Is.True);
        Assert.That(first![0], Is.EqualTo(5));
        feed.Close();
        Assert.That(feed.Push(packet), Is.False);
    }

    [Test]
    public void MusicDucksForSpeechAndEachWireIsIndependent()
    {
        var mixer = new RadioStudioMixer();
        var input = new byte[2 * RadioStudioFeed.LaneBytes];
        for (var i = 0; i < RadioStudioFeed.LaneBytes; i += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(i), 10000);
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(i + RadioStudioFeed.LaneBytes), 4000);
        }

        int Mix(float music, float mic)
        {
            var bytes = mixer.Mix(input, music, mic, 1);
            var pcm = new short[MsgRadioStudioFrame.Samples];
            VoiceFormats.Decode(bytes, 4, pcm);
            return pcm[^1];
        }

        Assert.That(Mix(1, 0), Is.EqualTo(10000).Within(50));
        for (var i = 0; i < 6; i++)
            Mix(1, 1);
        Assert.That(Mix(1, 1), Is.EqualTo(6600).Within(100));
        Assert.That(Mix(0, 1), Is.EqualTo(4000).Within(50));
        Assert.That(Mix(0, 0), Is.EqualTo(0).Within(50));
        for (var i = 0; i < 80; i++)
            Mix(1, 0);
        Assert.That(Mix(1, 0), Is.EqualTo(10000).Within(100));
    }

    [Test]
    public async Task StudioSocketStaysIndependentWhenVoiceIsDisabledOrToggled()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var web = server.ResolveDependency<VoiceChatManager>();
        RadioStudioFeed feed = null!;
        RadioStudioLink link = null!;
        int port = 0;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.VoiceChatEnabled, false);
            server.CfgMan.SetCVar(GoobCVars.VoiceChatWebSocketBind, "127.0.0.1:0");
            Assert.That(web.CanUseVoice(pair.Player!), Is.False);
            feed = web.OpenStudio(out link)!;
            Assert.That(feed, Is.Not.Null);
            port = web.StudioPort;
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = new ClientWebSocket();
        var ct = timeout.Token;
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/voice/ws"), ct);
        var auth = JsonSerializer.SerializeToUtf8Bytes(new { t = "studio", token = link.Ticket });
        await socket.SendAsync(auth.AsMemory(), WebSocketMessageType.Text, true, ct);
        var response = new byte[256];
        var result = await socket.ReceiveAsync(response.AsMemory(), ct);
        Assert.That(Encoding.UTF8.GetString(response, 0, result.Count), Does.Contain("ready"));
        Assert.That(feed.Connected, Is.True);
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.VoiceChatEnabled, true);
            server.CfgMan.SetCVar(GoobCVars.VoiceChatEnabled, false);
            Assert.That(web.CanUseVoice(pair.Player!), Is.False);
            Assert.That(web.IsWebConnected(pair.Player!.UserId), Is.False);
            Assert.That(web.StudioPort, Is.EqualTo(port));
        });
        var packet = new byte[2 * RadioStudioFeed.LaneBytes];
        packet[^1] = 22;
        await socket.SendAsync(packet.AsMemory(), WebSocketMessageType.Binary, true, ct);
        byte[]? received;
        while (!feed.TryRead(out received))
            await Task.Delay(10, ct);
        Assert.That(received, Is.EqualTo(packet));
        await server.WaitPost(() => web.CloseStudio(feed));
        Assert.That(feed.Ended, Is.True);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PassengerCanBroadcastWhileNearLinkedMixer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.VoiceChatEnabled, false);
            server.CfgMan.SetCVar(GoobCVars.VoiceChatWebSocketBind, "127.0.0.1:0");
            var em = server.EntMan;
            var desk = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationRadioMixerComponent>(desk);
            var rig = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<RadioRigComponent>(rig);
            var tx = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationRadioServerComponent>(tx);
            var transform = server.System<SharedTransformSystem>();
            transform.AnchorEntity(tx, em.GetComponent<TransformComponent>(tx));
            var links = server.System<SharedDeviceLinkSystem>();
            links.EnsureSourcePorts(tx, "StationRadioServerPort");
            links.EnsureSourcePorts(desk, "StationRadioMixerPort");
            links.EnsureSinkPorts(rig, "StationRadioRigPort");
            Assert.That(links.ToggleLink(null, tx, rig, "StationRadioServerPort", "StationRadioRigPort"), Is.True);
            Assert.That(links.ToggleLink(null, desk, rig, "StationRadioMixerPort", "StationRadioRigPort"), Is.True);
            var actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, actor, mind: mind.Comp);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            server.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");
            var studio = server.System<RadioStudioSystem>();
            var web = server.ResolveDependency<VoiceChatManager>();
            Assert.That(studio.OpenStudio(desk, actor), Is.Not.Null);
            studio.Update(0);
            Assert.That(web.StudioPort, Is.Positive);
            transform.SetCoordinates(actor, map.GridCoords.Offset(new Vector2(20, 0)));
            studio.Update(0);
            Assert.That(web.StudioPort, Is.Zero);
            Assert.That(studio.OpenStudio(desk, actor), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NearestPoweredRadioUsesListenerVolumeAndNotInstrumentVolume()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            client.CfgMan.SetCVar(PirateVars.StationRadioInstrumentVolume, 0f);
            client.CfgMan.SetCVar(PirateVars.StationRadioReceiverVolume, 0.5f);
            client.System<SharedMapSystem>().CreateMap(out var mapId);
            var listener = new MapCoordinates(Vector2.Zero, mapId);
            var em = client.EntMan;
            var near = em.EnsureComponent<StationRadioReceiverComponent>(em.SpawnEntity(null, new MapCoordinates(2, 0, mapId)));
            var far = em.EnsureComponent<StationRadioReceiverComponent>(em.SpawnEntity(null, new MapCoordinates(5, 0, mapId)));
            near.StudioStream = 1;
            near.Volume = 0.5f;
            far.StudioStream = 2;
            var playback = client.System<RadioStudioPlaybackSystem>();
            Assert.That(playback.FindReceiver(listener, out var sound), Is.EqualTo(1));
            Assert.That(sound.Gain, Is.EqualTo(0.25f));
            near.Active = false;
            Assert.That(playback.FindReceiver(listener, out _), Is.EqualTo(2));
            client.CfgMan.SetCVar(PirateVars.StationRadioReceiverVolume, 0f);
            Assert.That(playback.FindReceiver(listener, out _), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
}
