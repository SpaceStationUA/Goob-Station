// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._EstacaoPirata.Cards.Card;
using Content.Shared._EstacaoPirata.Cards.Stack;
using Robust.Client.GameObjects;

namespace Content.Client._EstacaoPirata.Cards;

public sealed partial class CardSpriteSystem
{
    [Dependency] private readonly SpriteSystem _sprites = default!;

    /// <summary>
    /// Public animations must never copy the faces of a card or a whole hand.
    /// Keep the effect's default sprite if the top card has not replicated yet.
    /// </summary>
    public bool HandleCardAnimation(EntityUid source, EntityUid effect)
    {
        if (TryComp<CardStackComponent>(source, out var stack))
        {
            if (stack.Cards.Count == 0)
                return true;

            source = stack.Cards[^1];
        }

        if (!TryComp<CardComponent>(source, out var card))
            return stack != null;

        // Interaction particles start with a hand layer, pickup clones start empty.
        if (_sprites.LayerExists(effect, 0))
            _sprites.RemoveLayer(effect, 0);

        foreach (var layer in card.BackSprite)
            _sprites.AddLayer(effect, layer);

        return true;
    }
}
