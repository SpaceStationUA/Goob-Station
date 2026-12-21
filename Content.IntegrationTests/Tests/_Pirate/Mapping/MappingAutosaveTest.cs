// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Mapping;
using Content.Shared.CCVar;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate.Mapping;

[TestFixture]
public sealed class MappingAutosaveTest
{
    [Test]
    public async Task WindowsPathsProduceReadableMapAutosaves()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.AutosaveEnabled, true);
            server.CfgMan.SetCVar(CCVars.AutosaveDirectory, @"Mapping\Autosaves");
            server.CfgMan.SetCVar(CCVars.AutosaveInterval, -1f); // Make the save due without waiting for wall time.
            var map = server.System<SharedMapSystem>().CreateMap(runMapInit: false);
            var mapping = server.System<MappingSystem>();
            mapping.ToggleAutosave(map, @"Maps\Test.yml");
            mapping.Update(0f);
            mapping.ToggleAutosave(map);

            var data = server.ResolveDependency<IResourceManager>().UserData;
            var directory = new ResPath("/Mapping/Autosaves/Test.yml");
            var file = data.DirectoryEntries(directory).Single();
            Assert.That(file, Does.EndWith("-AUTO.yml"));
            Assert.That(server.System<MapLoaderSystem>().TryReadFile(directory / file, out _), Is.True);
        });

        await pair.CleanReturnAsync();
    }
}
