// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client._White.ItemSlotRenderer;
using Content.Goobstation.UIKit.UserInterface.Controls;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate.Chat;

[TestFixture]
public sealed class ExamineSpriteTest
{
    [Test]
    public async Task EvidenceBagFitsChatIconRegardlessOfSlotTexture()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var bag = client.EntMan.Spawn("EvidenceBag");
            var sprites = client.System<SpriteSystem>();
            var slot = client.EntMan.GetComponent<ItemSlotRendererComponent>(bag).CachedRT["slot"];
            var id = client.EntMan.GetNetEntity(bag).Id;
            var message = FormattedMessage.FromMarkupOrThrow($"[enttex id={id} size=14/]");
            var node = message.Single(n => n.Name == "enttex" && !n.Closing);
            var tag = client.ResolveDependency<MarkupTagManager>().GetMarkupTagHandler("enttex")!;

            void CheckScale(float expected)
            {
                Assert.That(tag.TryCreateControl(node, out var control), Is.True);
                using var view = (StaticSpriteView) control!;
                Assert.That(view.SetSize, Is.EqualTo(new Vector2(28)));
                Assert.That(view.Scale, Is.EqualTo(new Vector2(expected)));
            }

            CheckScale(28f / 32f);
            sprites.LayerSetTexture(bag, 0, Texture.Transparent);
            CheckScale(28f / 32f);
            sprites.LayerSetTexture(bag, 0, slot.Texture);
            CheckScale(28f / 32f);

            // Both axes must scale equally and the outermost edge must fit around the origin.
            sprites.LayerSetScale(bag, 1, new Vector2(2, 1));
            CheckScale(28f / 64f);
            sprites.LayerSetOffset(bag, 1, new Vector2(0.5f, 0));
            CheckScale(28f / 96f);

            sprites.SetVisible(bag, false);
            CheckScale(0);
            client.EntMan.DeleteEntity(bag);
            CheckScale(0);
        });
        await pair.CleanReturnAsync();
    }
}
