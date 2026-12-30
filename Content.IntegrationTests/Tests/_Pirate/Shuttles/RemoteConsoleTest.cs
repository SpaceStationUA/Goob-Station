// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.DeviceLinking.Systems;
using Content.Server.Power.Components;
using Content.Server.Shuttles;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Components;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Emag.Systems;
using Content.Shared.Interaction;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Shuttles;

[TestFixture]
public sealed class RemoteConsoleTest
{
    private const string Transmitter = "ShuttleDroneTransmitter";
    private const string Receiver = "ShuttleDroneReceiver";

    [Test]
    public async Task RemoteRequiresBothAccessesAndReleasesControlOnDisconnect()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var links = server.System<DeviceLinkSystem>();
            var ui = server.System<SharedUserInterfaceSystem>();
            var consoles = server.System<ShuttleConsoleSystem>();
            var access = server.System<SharedAccessSystem>();
            var xforms = server.System<SharedTransformSystem>();
            var maps = server.System<SharedMapSystem>();
            var pilot = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, pilot);
            em.EnsureComponent<AccessComponent>(pilot);

            EntityUid Computer(string prototype, int x)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                var uid = em.SpawnAttachedTo(prototype, new EntityCoordinates(map.Grid, x + 0.5f, 0.5f));
                em.GetComponent<ApcPowerReceiverComponent>(uid).Powered = true;
                return uid;
            }

            var remote = Computer("ComputerShuttleRemoteControlSystemSecurity", 0);
            var helm = Computer("ComputerShuttle", 1);
            var spare = Computer("ComputerShuttle", 2);
            var cargo = Computer("ComputerShuttleCargo", 3);
            var drone = em.GetComponent<DroneConsoleComponent>(remote);
            var reader = em.EnsureComponent<AccessReaderComponent>(helm);
            server.System<AccessReaderSystem>().TryAddAccess((helm, reader), "Command");
            const ShuttleConsoleUiKey key = ShuttleConsoleUiKey.Key;

            void Activate() => em.EventBus.RaiseLocalEvent(remote, new ActivateInWorldEvent(pilot, remote, true));
            void AssertClosed()
            {
                Assert.That(ui.IsUiOpen(remote, key, pilot), Is.False);
                Assert.That(em.HasComponent<PilotComponent>(pilot), Is.False);
                Assert.That(drone.Entity, Is.Null);
                Assert.That(ui.TryGetUiState<ShuttleBoundUserInterfaceState>(remote, key, out _), Is.False);
            }

            Assert.That(access.TrySetTags(pilot, ["Security"]), Is.True);
            Assert.That(links.ToggleLink(pilot, remote, helm, Transmitter, Receiver), Is.False);
            Assert.That(consoles.GetDroneConsole(remote), Is.Null);
            Assert.That(access.TrySetTags(pilot, ["Security", "Command"]), Is.True);
            // Reject the unsupported endpoints even when a mapper adds a receiver to them.
            links.EnsureSinkPorts(cargo, Receiver);
            links.EnsureSinkPorts(remote, Receiver);
            Assert.That(links.ToggleLink(pilot, remote, cargo, Transmitter, Receiver), Is.False);
            Assert.That(links.ToggleLink(pilot, remote, remote, Transmitter, Receiver), Is.False);
            links.LinkDefaults(pilot, remote, helm);
            Assert.That(consoles.GetDroneConsole(remote), Is.EqualTo(helm));
            Assert.That(links.ToggleLink(pilot, remote, spare, Transmitter, Receiver), Is.False);
            Assert.That(links.ToggleLink(pilot, remote, spare, "SignalShuttleConsole1", Receiver), Is.False);

            Assert.That(access.TrySetTags(pilot, ["Security"]), Is.True);
            Activate();
            AssertClosed();
            Assert.That(access.TrySetTags(pilot, ["Command"]), Is.True);
            Activate();
            AssertClosed();
            Assert.That(access.TrySetTags(pilot, ["Security", "Command"]), Is.True);

            // An occupied second helm on this hull also blocks the remote.
            var onboard = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.AddComponent<PilotComponent>(onboard).Console = spare;
            Activate();
            AssertClosed();
            em.RemoveComponent<PilotComponent>(onboard);

            Activate();
            Assert.That(ui.IsUiOpen(remote, key, pilot), Is.True);
            Assert.That(consoles.GetRemoteRadarSource(remote, pilot), Is.EqualTo(helm));
            Assert.That(consoles.GetRemoteRadarSource(remote, onboard), Is.Null);
            Assert.That(em.GetComponent<PilotComponent>(pilot).Console, Is.EqualTo(remote));
            Assert.That(drone.Entity, Is.EqualTo(helm));
            Assert.That(ui.TryGetUiState<ShuttleBoundUserInterfaceState>(remote, key, out _), Is.True);
            Activate();
            consoles.RefreshDroneConsoles();
            AssertClosed();

            Activate();
            Assert.That(access.TrySetTags(pilot, ["Security"]), Is.True);
            var attempt = new BoundUserInterfaceMessageAttempt(pilot, remote, key, new UndockRequestMessage());
            em.EventBus.RaiseLocalEvent(remote, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
            Assert.That(consoles.GetRemoteRadarSource(remote, pilot), Is.Null);
            consoles.Update(0);
            AssertClosed();

            Assert.That(access.TrySetTags(pilot, ["Security", "Command"]), Is.True);
            Activate();
            Assert.That(drone.Entity, Is.EqualTo(helm));
            links.RemoveSinkFromSource(remote, helm);
            AssertClosed();
            Assert.That(consoles.GetDroneConsole(remote), Is.Null);

            links.LinkDefaults(pilot, remote, spare);
            Activate();
            Assert.That(drone.Entity, Is.EqualTo(spare));
            xforms.Unanchor(spare);
            AssertClosed();
            Assert.That(links.GetLinkedSinks(remote, Transmitter), Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RadarSettingsRefreshDecksRejectInvalidInputAndProtectStation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var lower = await pair.CreateTestMap();
        var upper = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var ui = server.System<SharedUserInterfaceSystem>();
            var shuttles = server.System<ShuttleSystem>();
            var user = em.SpawnAttachedTo("MobHuman", upper.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var lowerLinks = em.EnsureComponent<CEZLinkedGridComponent>(lower.Grid);
            var upperLinks = em.EnsureComponent<CEZLinkedGridComponent>(upper.Grid);
            lowerLinks.PeerGrids[1] = upper.Grid;
            upperLinks.Depth = 1;
            upperLinks.PeerGrids[0] = lower.Grid;
            var console = em.SpawnAttachedTo("ComputerIFF", upper.GridCoords);
            em.GetComponent<ApcPowerReceiverComponent>(console).Powered = true;
            const IFFConsoleUiKey key = IFFConsoleUiKey.Key;
            Assert.That(ui.TryOpenUi(console, key, user), Is.True);

            void Apply(string? name, Color color) => em.EventBus.RaiseLocalEvent(console,
                new IFFApplyRadarSettingsMessage { Name = name, Color = color, Actor = user, UiKey = key });

            void Toggle(bool show) => em.EventBus.RaiseLocalEvent(console,
                new IFFShowIFFMessage { Show = show, Actor = user, UiKey = key });

            Apply(" Орбіта ", Color.Blue.WithAlpha(0f));
            Assert.That(shuttles.GetIFFLabel(upper.Grid, true), Is.EqualTo("Орбіта"));
            Assert.That(shuttles.GetIFFColor(upper.Grid), Is.EqualTo(Color.Blue));
            Assert.That(shuttles.GetIFFColor(lower.Grid), Is.EqualTo(Color.Blue));
            Apply("Патруль", Color.Blue);
            Assert.That(ui.TryGetUiState<IFFConsoleBoundUserInterfaceState>(console, key, out var state), Is.True);
            Assert.That(state!.Name, Is.EqualTo("Патруль"));
            Assert.That(state.Color, Is.EqualTo(Color.Blue));

            foreach (var invalid in new[] { null, " ", "A\nБ", "[color=red]X", "А\u202eБ",
                         new string('A', IFFApplyRadarSettingsMessage.MaxCallsignLength + 1) })
                Apply(invalid, Color.Red);
            Apply("Невірний колір", new Color(float.NaN, 0f, 0f));
            Assert.That(shuttles.GetIFFLabel(lower.Grid, true), Is.EqualTo("Патруль"));
            Assert.That(shuttles.GetIFFColor(upper.Grid), Is.EqualTo(Color.Blue));

            var emag = new GotEmaggedEvent(user, EmagType.Interaction);
            em.EventBus.RaiseLocalEvent(console, ref emag);
            Assert.That(emag.Handled, Is.True);
            Toggle(false);
            Assert.That(ui.TryGetUiState<IFFConsoleBoundUserInterfaceState>(console, key, out state), Is.True);
            Assert.That(state!.Flags.HasFlag(IFFFlags.Hide), Is.True);
            Assert.That(shuttles.GetIFFLabel(lower.Grid), Is.Null);
            Toggle(true);
            Assert.That(shuttles.GetIFFLabel(lower.Grid), Is.EqualTo("Патруль"));

            em.EnsureComponent<BecomesStationComponent>(lower.Grid);
            Apply("Інша назва", Color.Red);
            Toggle(false);
            Assert.That(shuttles.GetIFFLabel(upper.Grid), Is.EqualTo("Патруль"));
            Assert.That(shuttles.GetIFFColor(upper.Grid), Is.EqualTo(Color.Blue));
            ui.CloseUi(console, key, user);
        });
        await pair.CleanReturnAsync();
    }
}
