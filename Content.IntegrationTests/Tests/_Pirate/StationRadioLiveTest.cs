// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections;
using System.Numerics;
using Content.Server._Pirate.StationRadio.Systems;
using Content.Server.Instruments;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Instruments;
using Moq;
using Robust.Client.Audio.Midi;
using Robust.Shared.Audio.Midi;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using ClientLive = Content.Client._Pirate.StationRadio.Systems.StationRadioLiveSystem;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationRadioLiveTest
{
    [TestCase(0, 0, false)]
    [TestCase(0, 60, true)]
    [TestCase(0, 61, false)]
    [TestCase(180, 60, true)]
    [TestCase(181, 60, false)]
    [TestCase(239, 1, true)]
    [TestCase(240, 1, false)]
    public void LiveBudgetCountsNotesNotBatches(int sent, int count, bool allowed)
    {
        Assert.That(StationRadioLiveSystem.FitsBudget(sent, count), Is.EqualTo(allowed));
    }

    [Test]
    public void ListenerOwnsVolumeAndOnlyLegalNotesReachTheSynth()
    {
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(0, 64, 127, 0)), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOff(0, 64, 0)), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.AllNotesOff(0, 0)), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(0, 128, 10, 0)), Is.False);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(0, 42, 255, 0)), Is.False);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.ControlChange(0, 11, 127, 0)), Is.False);
    }

    [Test]
    public void SeekingReleasesHeldKeysAndKeepsTheNextNoteWithoutResettingVolume()
    {
        var synth = new Mock<IMidiRenderer>(MockBehavior.Strict);
        var next = RobustMidiEvent.NoteOn(1, 60, 100, 42);
        var sequence = new MockSequence();
        synth.InSequence(sequence).Setup(s => s.StopAllNotes());
        synth.InSequence(sequence).Setup(s => s.SendMidiEvent(next, false));
        ClientLive.RelayNotes(synth.Object, [RobustMidiEvent.SystemReset(41), next], 0);
        synth.Verify(s => s.StopAllNotes(), Times.Once);
        synth.Verify(s => s.SendMidiEvent(next, false), Times.Once);
    }

    [Test]
    public void MutedChannelsStopHeldNotesWithoutBlockingOtherVoices()
    {
        var channels = new BitArray(RobustMidiEvent.MaxChannels);
        channels[0] = channels[15] = true;
        var muted = InstrumentSystem.GetChannelMask(channels);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(0, 60, 100, 0), muted), Is.False);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(15, 60, 100, 0), muted), Is.False);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(1, 60, 100, 0), muted), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(0, 60, 0, 0), muted), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOff(0, 60, 0), muted), Is.True);
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.AllNotesOff(15, 0), muted), Is.True);
        channels[15] = false;
        Assert.That(ClientLive.IsRelayNote(RobustMidiEvent.NoteOn(15, 60, 100, 0),
            InstrumentSystem.GetChannelMask(channels)), Is.True);
    }

    [Test]
    public async Task ListenerPicksOneNearestActiveReceiverAcrossOverlappingBroadcasts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var em = client.EntMan;
            var radio = client.System<ClientLive>();
            client.System<SharedMapSystem>().CreateMap(out var mapId);
            var listener = new MapCoordinates(Vector2.Zero, mapId);
            var near = em.SpawnEntity(null, new MapCoordinates(2f, 0f, mapId));
            var far = em.SpawnEntity(null, new MapCoordinates(6f, 0f, mapId));
            var first = em.EnsureComponent<StationRadioReceiverComponent>(near);
            var second = em.EnsureComponent<StationRadioReceiverComponent>(far);
            first.Live = new StationRadioLiveTrack(new NetEntity(100), 1, 0, false, false, 0.5f);
            second.Live = new StationRadioLiveTrack(new NetEntity(200), 1, 0, false, false);
            first.Volume = 0.5f;
            Assert.That(radio.TryFindReceiver(listener, out var chosen, out var track, out var gain), Is.True);
            Assert.That(chosen, Is.EqualTo(near));
            Assert.That(track.Instrument, Is.EqualTo(new NetEntity(100)));
            Assert.That(gain, Is.EqualTo(0.25f));
            first.Active = false;
            Assert.That(radio.TryFindReceiver(listener, out chosen, out track, out _), Is.True);
            Assert.That(chosen, Is.EqualTo(far));
            Assert.That(track.Instrument, Is.EqualTo(new NetEntity(200)));
            second.Volume = 0f;
            Assert.That(radio.TryFindReceiver(listener, out _, out _, out _), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LiveInputUsesTheRigRejectsOtherMusiciansAndStopsWhenDropped()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        EntityUid instrument = default;
        StationRadioReceiverComponent receiver = null!;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var desk = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationRadioMixerComponent>(desk);
            var rig = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<RadioRigComponent>(rig);
            var tx = em.SpawnAttachedTo(null, map.GridCoords.Offset(new Vector2(0.5f)));
            var transmitter = em.EnsureComponent<StationRadioServerComponent>(tx);
            server.System<SharedTransformSystem>().AnchorEntity(tx, em.GetComponent<TransformComponent>(tx));
            var links = server.System<SharedDeviceLinkSystem>();
            links.EnsureSourcePorts(tx, "StationRadioServerPort");
            links.EnsureSourcePorts(desk, "StationRadioMixerPort");
            links.EnsureSinkPorts(rig, "StationRadioRigPort");
            Assert.That(links.ToggleLink(null, tx, rig, "StationRadioServerPort", "StationRadioRigPort"), Is.True);
            Assert.That(links.ToggleLink(null, desk, rig, "StationRadioMixerPort", "StationRadioRigPort"), Is.True);

            var speaker = em.SpawnAttachedTo(null, map.GridCoords);
            receiver = em.EnsureComponent<StationRadioReceiverComponent>(speaker);
            var actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            instrument = em.SpawnAttachedTo("AcousticGuitarInstrument", map.GridCoords);
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(actor, instrument), Is.True);
            em.EventBus.RaiseLocalEvent(desk, new StationRadioLiveMessage(true)
            {
                Actor = actor,
                UiKey = StationRadioMixerUiKey.Key,
            });
            Assert.That(receiver.Live?.Instrument, Is.EqualTo(em.GetNetEntity(instrument)));
            var batch = new InstrumentRadioBatch(speaker, 5);
            em.EventBus.RaiseLocalEvent(instrument, ref batch);
            Assert.That(batch.Accepted, Is.False);
            batch = new InstrumentRadioBatch(actor, 5);
            em.EventBus.RaiseLocalEvent(instrument, ref batch);
            Assert.That(batch.Accepted, Is.True);

            var instruments = server.System<InstrumentSystem>();
            Entity<InstrumentComponent> entity = (instrument, em.GetComponent<InstrumentComponent>(instrument));
            instruments.Clean(instrument, entity.Comp);
            var release = new InstrumentMidiEventEvent(em.GetNetEntity(instrument), [RobustMidiEvent.AllNotesOff(0, 0)]);
            instruments.AnnotateRadioBatch(entity, actor, release);
            Assert.That(release.RadioMutedChannels, Is.EqualTo(0));
            instruments.AnnotateRadioBatch(entity, speaker, release);
            Assert.That(release.RadioMutedChannels, Is.Null);

            var radio = server.System<StationRadioReceiverSystem>();
            transmitter.LiveGain = 0.5f;
            transmitter.MasterGain = 0.4f;
            radio.SyncReceivers((tx, transmitter));
            Assert.That(receiver.Live?.Gain, Is.EqualTo(0.2f).Within(0.001));
            transmitter.MusicMuted = true;
            radio.SyncReceivers((tx, transmitter));
            Assert.That(receiver.Live, Is.Null);
            transmitter.MusicMuted = false;
            radio.SyncReceivers((tx, transmitter));
            Assert.That(receiver.Live, Is.Not.Null);

            Assert.That(hands.TryDrop(actor, instrument), Is.True);
            batch = new InstrumentRadioBatch(actor, 5);
            em.EventBus.RaiseLocalEvent(instrument, ref batch);
            Assert.That(batch.Accepted, Is.False);
        });
        await pair.RunTicksSync(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(receiver.Live, Is.Null);
            Assert.That(server.EntMan.HasComponent<StationRadioInputComponent>(instrument), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
