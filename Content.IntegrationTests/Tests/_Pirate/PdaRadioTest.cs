// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.PDA;
using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Client.Radio;
using Content.Server._Pirate.StationRadio.Systems;
using Content.Server.CartridgeLoader;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.CartridgeLoader;
using Content.Shared.PDA;
using Moq;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class PdaRadioTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task RadioFollowsTheHolderAfterClosingThePdaAndStopsOnDrop()
    {
        var pda = ToServer(await PlaceInHands("PassengerPDA"));
        var loader = Server.System<CartridgeLoaderSystem>();
        EntityUid program = default;
        EntityUid other = default;
        EntityUid server = default;
        StationRadioServerComponent transmitter = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(loader.TryGetProgram<PdaRadioCartridgeComponent>(pda, out var installed), Is.True);
            program = installed!.Value;
            Assert.That(SEntMan.HasComponent<StationRadioReceiverComponent>(program), Is.False);
            server = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            transmitter = SEntMan.EnsureComponent<StationRadioServerComponent>(server);
            Transform.AnchorEntity(server, SEntMan.GetComponent<TransformComponent>(server));
            transmitter.StudioStream = 42;
            SUiSys.OpenUi(pda, PdaUiKey.Key, SPlayer);
        });

        await RunTicks(10);
        await Server.WaitPost(() => loader.ActivateProgram(pda, program));
        await RunTicks(10);
        var window = GetWindow<PdaMenu>();
        var power = GetControlFromChildren<Button>(window.ProgramView, true);
        Assert.That(power.Disabled, Is.False);
        await ClickControl(power);
        await RunTicks(10);
        var audience = Server.System<StationRadioServerSystem>();
        await Server.WaitAssertion(() =>
        {
            var radio = SEntMan.GetComponent<StationRadioReceiverComponent>(program);
            Assert.That(radio.PersonalListener, Is.EqualTo(SPlayer));
            other = SEntMan.SpawnAttachedTo("MobHuman", MapData.GridCoords);
            var bystander = new Mock<ICommonSession>();
            bystander.SetupGet(session => session.AttachedEntity).Returns(other);
            Assert.That(radio.SessionSpecific, Is.True);
            Assert.That(SEntMan.CanGetComponentState(SEntMan.EventBus, radio, ServerSession), Is.True);
            Assert.That(SEntMan.CanGetComponentState(SEntMan.EventBus, radio, bystander.Object), Is.False);
            Assert.That(radio.StudioStream, Is.EqualTo(42));
            Assert.That(audience.CountListeners((server, transmitter)), Is.EqualTo(1));

            void Send(bool enabled, float volume) => SEntMan.EventBus.RaiseLocalEvent(pda,
                new CartridgeUiMessage(new PdaRadioMessage(enabled, volume)) { Actor = SPlayer, UiKey = PdaUiKey.Key });

            Send(true, 0f);
            Assert.That(audience.CountListeners((server, transmitter)), Is.Zero);
            Send(true, 0.4f);
            Send(true, float.NaN);
            Assert.That(radio.Volume, Is.EqualTo(0.4f));

            // Another transmitter briefly sharing coverage cannot take over or clear the PDA.
            var receivers = Server.System<StationRadioReceiverSystem>();
            var second = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            Transform.AnchorEntity(second, SEntMan.GetComponent<TransformComponent>(second));
            var otherStation = SEntMan.EnsureComponent<StationRadioServerComponent>(second);
            otherStation.StudioStream = 100;
            receivers.SyncReceivers((second, otherStation));
            Assert.That(radio.StudioStream, Is.EqualTo(42));
            Assert.That(audience.CountListeners((second, otherStation)), Is.Zero);
            receivers.StopAllReceivers(second);
            Assert.That(radio.StudioStream, Is.EqualTo(42));
            SEntMan.DeleteEntity(second);

            var speaker = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            SEntMan.EnsureComponent<StationRadioReceiverComponent>(speaker);
            Assert.That(audience.CountListeners((server, transmitter)), Is.EqualTo(1));
            loader.DeactivateProgram(pda, program);
            SUiSys.CloseUi(pda, PdaUiKey.Key, SPlayer);
            Send(false, 0f);
            transmitter.StudioStream = 43;
            receivers.PlayTrack((server, transmitter), server,
                new SoundPathSpecifier("/Audio/_Goobstation/RadioStation/music/BoogieParty.ogg"));
            Assert.That(radio.StudioStream, Is.EqualTo(43));
        });

        await RunTicks(15);
        await Client.WaitAssertion(() =>
        {
            var playback = Client.System<RadioStudioPlaybackSystem>();
            Assert.That(playback.FindReceiver(MapCoordinates.Nullspace, out var sound), Is.EqualTo(43));
            Assert.That(sound.Global, Is.True);
            var volume = Client.CfgMan.GetCVar(PirateVars.StationRadioReceiverVolume);
            Assert.That(sound.Gain, Is.EqualTo(volume * 0.4f).Within(0.001f));
            var radio = CEntMan.GetComponent<StationRadioReceiverComponent>(Pair.ToClientUid(program));
            var track = radio.Streams.Values.Single();
            Assert.That(CEntMan.GetComponent<AudioComponent>(track.Stream).Global, Is.True);
        });

        await Drop();
        await Server.WaitAssertion(() => Assert.That(HandSys.TryPickup(other, pda), Is.True));
        await RunTicks(30);
        Assert.That(SEntMan.HasComponent<StationRadioReceiverComponent>(program), Is.False);
        await Client.WaitAssertion(() =>
        {
            var playback = Client.System<RadioStudioPlaybackSystem>();
            Assert.That(playback.FindReceiver(MapCoordinates.Nullspace, out _), Is.Zero);
        });
    }
}
