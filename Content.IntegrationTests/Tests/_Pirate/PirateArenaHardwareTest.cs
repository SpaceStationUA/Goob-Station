// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PirateArenaHardwareTest
{
    [Test]
    public async Task DeletingTvDoesNotUnplugTerminatingCable()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var console = em.SpawnAttachedTo("ADTArenaConsole", map.GridCoords);
            var tv = em.SpawnAttachedTo("ADTArenaTv", map.GridCoords);
            var cable = em.SpawnAttachedTo("ADTArenaHdmiCable", map.GridCoords);
            var screen = em.GetComponent<ADTArenaTvComponent>(tv);
            var device = em.GetComponent<ADTArenaConsoleComponent>(console);
            var containers = server.System<SharedContainerSystem>();
            var slot = containers.EnsureContainer<ContainerSlot>(tv, screen.CableSlot);
            Assert.That(containers.Insert(cable, slot), Is.True);
            screen.Console = console;
            device.Tv = tv;
            var hdmi = em.GetComponent<ADTArenaHdmiCableComponent>(cable);
            hdmi.Console = console;
            hdmi.Tv = tv;

            em.DeleteEntity(tv);
            Assert.That(em.EntityExists(cable), Is.False);
            Assert.That(device.Tv, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MouseCannotDisconnectArenaHardware()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var loc = server.ResolveDependency<ILocalizationManager>();
            var culture = loc.DefaultCulture;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var em = server.EntMan;
                var mouse = em.SpawnAttachedTo("MobMouse", map.GridCoords);
                var human = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var console = em.SpawnAttachedTo("ADTArenaConsole", map.GridCoords);
                var tv = em.SpawnAttachedTo("ADTArenaTv", map.GridCoords);
                var pad = em.SpawnAttachedTo("ADTArenaGamepadBlue", map.GridCoords);
                var screen = em.GetComponent<ADTArenaTvComponent>(tv);
                screen.Console = console;
                em.GetComponent<ADTArenaGamepadComponent>(pad).Console = console;

                var verbs = server.System<SharedVerbSystem>();
                Check(tv, "adt-arena-verb-unplug");
                Check(tv, "adt-arena-verb-tv-on");
                screen.Enabled = true;
                Check(tv, "adt-arena-verb-tv-off");
                Check(pad, "adt-arena-verb-unpair");

                void Check(EntityUid target, string key)
                {
                    var text = loc.GetString(key);
                    bool HasVerb(EntityUid user) => verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb))
                        .Any(verb => verb.Text == text);

                    Assert.That(HasVerb(human), Is.True, key);
                    Assert.That(HasVerb(mouse), Is.False, key);
                }
            }
            finally
            {
                loc.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
