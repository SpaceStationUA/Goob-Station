// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Server.Database;
using Content.Shared._Pirate.Knowledge;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Preferences.Loadouts.Effects;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Preferences
{
    [TestFixture]
    public sealed class ServerDbSqliteTests
    {
        [TestPrototypes]
        private const string Prototypes = @"
- type: dataset
  id: sqlite_test_names_first_male
  values:
  - Aaden

- type: dataset
  id: sqlite_test_names_first_female
  values:
  - Aaliyah

- type: dataset
  id: sqlite_test_names_last
  values:
  - Ackerley";

        private static HumanoidCharacterProfile CharlieCharlieson()
        {
            return new()
            {
                Name = "Charlie Charlieson",
                FlavorText = "The biggest boy around.",
                Species = "Human",
                Age = 21,
                Appearance = new(
                    "Afro",
                    Color.Aqua,
                    "Shaved",
                    Color.Aquamarine,
                    Color.Azure,
                    Color.Beige,
                    new ())
            };
        }

        private static ServerDbSqlite GetDb(RobustIntegrationTest.ServerIntegrationInstance server)
        {
            var cfg = server.ResolveDependency<IConfigurationManager>();
            var opsLog = server.ResolveDependency<ILogManager>().GetSawmill("db.ops");
            var builder = new DbContextOptionsBuilder<SqliteServerDbContext>();
            var conn = new SqliteConnection("Data Source=:memory:");
            conn.Open();
            builder.UseSqlite(conn);
            return new ServerDbSqlite(() => builder.Options, true, cfg, true, opsLog);
        }

        [Test]
        public async Task TestUserDoesNotExist()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            // Database should be empty so a new GUID should do it.
            Assert.That(await db.GetPlayerPreferencesAsync(NewUserId()), Is.Null);

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestInitPrefs()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            var username = new NetUserId(new Guid("640bd619-fc8d-4fe2-bf3c-4a5fb17d6ddd"));
            const int slot = 0;
            var originalProfile = CharlieCharlieson();
            await db.InitPrefsAsync(username, originalProfile);
            var prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(prefs.Characters.Single(p => p.Key == slot).Value.MemberwiseEquals(originalProfile));
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task PirateKnowledgeProfileRoundTripsUpdatesAndClears()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            var username = new NetUserId(new Guid("26680d34-027b-4f89-8bd7-9c81de987b3d"));
            var original = CharlieCharlieson().WithKnowledge(new KnowledgeProfile(new Dictionary<EntProtoId, int>
            {
                ["FabricationKnowledge"] = 2,
                ["FirstAidKnowledge"] = 1,
            }));

            await db.InitPrefsAsync(username, original);
            var loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(username))!.Characters[0];
            Assert.Multiple(() =>
            {
                Assert.That(loaded.MemberwiseEquals(original), Is.True);
                Assert.That(loaded.Knowledge.Mastery, Is.EquivalentTo(original.Knowledge.Mastery));
                Assert.That(loaded.Knowledge.Mastery, Is.Not.SameAs(original.Knowledge.Mastery));
            });

            var updated = new HumanoidCharacterProfile(original);
            updated.Knowledge.Mastery.Remove("FabricationKnowledge");
            updated.Knowledge.Mastery["FirstAidKnowledge"] = 3;
            updated.Knowledge.Mastery["ShootingKnowledge"] = 2;
            await db.SaveCharacterSlotAsync(username, updated, 0);

            loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(username))!.Characters[0];
            Assert.That(loaded.Knowledge.Mastery, Is.EquivalentTo(new Dictionary<EntProtoId, int>
            {
                ["FirstAidKnowledge"] = 3,
                ["ShootingKnowledge"] = 2,
            }), "In-place dictionary changes were not detected by the EF value comparer.");

            var cleared = new HumanoidCharacterProfile(updated).WithKnowledge(new KnowledgeProfile());
            await db.SaveCharacterSlotAsync(username, cleared, 0);

            loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(username))!.Characters[0];
            Assert.That(loaded.Knowledge.Mastery, Is.Empty,
                "Clearing a character's selected masteries left stale JSON data in the database.");

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestDeleteCharacter()
        {
            var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var db = GetDb(server);
            var username = new NetUserId(new Guid("640bd619-fc8d-4fe2-bf3c-4a5fb17d6ddd"));
            await db.InitPrefsAsync(username, new HumanoidCharacterProfile());
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 1);
            await db.SaveSelectedCharacterIndexAsync(username, 1);
            await db.SaveCharacterSlotAsync(username, null, 1);
            var prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(!prefs.Characters.Any(p => p.Key != 0));
            Assert.That(prefs.SelectedCharacterIndex, Is.Zero); // Pirate: deleting the selected slot must move the selection.

            // Pirate: the database still has slot 0 selected when the preceding selection failed.
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 1);
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 2);
            await db.DeleteSlotAndSetSelectedIndex(username, 0, 2);
            prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(prefs.SelectedCharacterIndex, Is.EqualTo(2));
            Assert.That(prefs.Characters.ContainsKey(0), Is.False);

            await db.DeleteSlotAndSetSelectedIndex(username, 2, 3);
            await db.DeleteSlotAndSetSelectedIndex(username, 1, 3);
            prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(prefs.Characters.Keys, Is.EquivalentTo(new[] { 1 }));
            Assert.That(prefs.SelectedCharacterIndex, Is.EqualTo(1));

            // Pirate: selection is deferred until the missing profile is successfully saved.
            await db.SaveSelectedCharacterIndexAsync(username, 3);
            Assert.That((await db.GetPlayerPreferencesAsync(username))!.SelectedCharacterIndex, Is.EqualTo(1));
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 3, selected: true);
            Assert.That((await db.GetPlayerPreferencesAsync(username))!.SelectedCharacterIndex, Is.EqualTo(3));
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 2);
            Assert.That((await db.GetPlayerPreferencesAsync(username))!.SelectedCharacterIndex, Is.EqualTo(3));
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestNoPendingDatabaseChanges()
        {
            var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var db = GetDb(server);
            Assert.That(async () => await db.HasPendingModelChanges(), Is.False,
                "The database has pending model changes. Add a new migration to apply them. See https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations");
            await pair.CleanReturnAsync();
        }

        private static NetUserId NewUserId()
        {
            return new(Guid.NewGuid());
        }
    }
}
