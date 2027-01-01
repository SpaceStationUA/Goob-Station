// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Goobstation.Shared.ObraDinn;
using Content.Shared._Pirate.CustomMarkings;
using Content.Shared.Body.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Speech;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests._Pirate.ObraDinn;

[TestFixture]
public sealed class ObraDinnClockTest
{
    [Test]
    public async Task WatchReplaysTheSceneWithoutSpawningMobsOrDollOrgans()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var facing = Angle.FromDegrees(90);
        EntityUid dollEcho = default;
        EntityUid catEcho = default;

        await server.WaitAssertion(() =>
        {
            var transforms = server.System<SharedTransformSystem>();
            var victim = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var doll = em.SpawnAttachedTo("MobDoll", map.GridCoords);
            var cat = em.SpawnAttachedTo("MobCat", map.GridCoords);
            em.SpawnAttachedTo("OrganDollHeart", map.GridCoords);
            transforms.SetLocalRotation(doll, facing);
            var original = em.GetComponent<HumanoidAppearanceComponent>(doll);
            original.EyeColor = Color.Blue;
            var hidden = new CustomMarking(new string('a', 64), CustomMarkingPlacement.Skin);
            original.CustomMarkings.Add(hidden);
            original.HiddenCustomMarkings.Add(hidden);
            server.System<MobStateSystem>().ChangeMobState(victim, MobState.Dead);
            var body = em.GetComponent<ObraDinnBodyComponent>(victim);
            Assert.That(body.Witnesses.Select(w => w.Prototype.Id), Is.EquivalentTo(new[] { "MobHuman", "MobDoll", "MobCat" }));
            original.EyeColor = Color.Red;
            original.HiddenCustomMarkings.Clear();
            original.CustomMarkings.Clear();
            em.DeleteEntity(cat);
            transforms.SetLocalRotation(doll, Angle.Zero);

            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var watch = em.SpawnAttachedTo("ObraDinnClock", map.GridCoords);
            var clock = em.GetComponent<ObraDinnClockComponent>(watch);
            em.EventBus.RaiseLocalEvent(watch, new AfterInteractEvent(user, watch, victim, map.GridCoords, false));
            Assert.That(clock.Location, Is.Null);
            em.EventBus.RaiseLocalEvent(watch, new AfterInteractEvent(user, watch, victim, map.GridCoords, true));
            Assert.That(clock.Location, Is.EqualTo(body.Location));
            Assert.That(clock.TimeOfDeath, Is.EqualTo(server.Timing.CurTime));

            void UseAt(float distance)
            {
                transforms.SetCoordinates(user, map.GridCoords.Offset(new Vector2(distance, 0)));
                clock.Cooldown = TimeSpan.Zero;
                em.EventBus.RaiseLocalEvent(watch, new UseInHandEvent(user));
            }

            UseAt(8);
            UseAt(7);
            UseAt(3.1f);
            Assert.That(clock.Location, Is.Not.Null);
            Assert.That(em.EntityQuery<ObraDinnHologramComponent>(), Is.Empty);
            UseAt(3);
            Assert.That(clock.Location, Is.Null);
            Assert.That(clock.Witnesses, Is.Empty);
            Assert.That(clock.Cooldown, Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(45)));
            Assert.That(body.Witnesses, Has.Count.EqualTo(3));

            var echoes = em.AllEntities<ObraDinnHologramComponent>();
            Assert.That(echoes, Has.Length.EqualTo(3));
            foreach (var echo in echoes)
            {
                Assert.That(em.HasComponent<MobStateComponent>(echo.Owner), Is.False);
                Assert.That(em.HasComponent<BodyComponent>(echo.Owner), Is.False);
                Assert.That(em.GetComponent<TimedDespawnComponent>(echo.Owner).Lifetime, Is.EqualTo(45f));
            }

            dollEcho = echoes.Single(e => e.Comp.SpritePrototype?.Id == "MobDoll").Owner;
            catEcho = echoes.Single(e => e.Comp.SpritePrototype?.Id == "MobCat").Owner;
            Assert.That(em.GetComponent<TransformComponent>(dollEcho).LocalRotation, Is.EqualTo(facing));
            var appearance = em.GetComponent<HumanoidAppearanceComponent>(dollEcho);
            Assert.That(appearance.EyeColor, Is.EqualTo(Color.Blue));
            Assert.That(appearance.CustomMarkings, Does.Not.Contain(hidden));
            var name = body.Witnesses.Single(w => w.Prototype.Id == "MobDoll").Name;
            em.EventBus.RaiseLocalEvent(dollEcho, new ListenEvent(name.ToUpperInvariant(), user));
            Assert.That(em.GetComponent<MetaDataComponent>(dollEcho).EntityName, Is.EqualTo(name));
        });

        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var doll = pair.ToClientUid(dollEcho);
            Assert.That(client.GetComponent<HumanoidAppearanceComponent>(doll).EyeColor, Is.EqualTo(Color.Blue));
            var sprite = client.GetComponent<SpriteComponent>(doll);
            var sprites = pair.Client.System<SpriteSystem>();
            Assert.That(sprites.LayerMapTryGet((doll, sprite), HumanoidVisualLayers.Head, out var head, false), Is.True);
            Assert.That(sprite[head].Visible && sprite[head].RsiState.IsValid, Is.True);
            var cat = client.GetComponent<SpriteComponent>(pair.ToClientUid(catEcho));
            Assert.That(cat.AllLayers.Any(layer => layer.Visible && layer.RsiState.IsValid), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
