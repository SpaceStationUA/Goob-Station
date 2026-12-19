// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: hand crafting inspired by Trauma #974 and Starlight #4351.
// Use the existing predicted interaction instead of adding a UI component to every stack.

using Content.Client.Hands.Systems;
using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.Construction;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Interaction.Events;
using Content.Shared.Stacks;
using Content.Shared.Whitelist;
using Robust.Client.Placement;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Construction;

public sealed partial class ConstructionSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlacementManager _placement = default!;
    [Dependency] private readonly HandsSystem _hands = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelists = default!;

    private SimpleRadialMenu? _materialMenu;

    internal static readonly Dictionary<string, string[]> Shortcuts = new()
    {
        ["Steel"] = ["MetalRod", "TileSteel"],
        ["Glass"] = ["Window", "WindowDiagonal", "WindowDirectional"],
        ["MetalRod"] = ["Grille", "Table", "Catwalk", "Railing", "RailingCorner"],
    };

    private void InitializeShortcuts()
    {
        SubscribeLocalEvent<StackComponent, UseInHandEvent>(OnMaterialUsed);
    }

    private void OnMaterialUsed(EntityUid uid, StackComponent stack, UseInHandEvent args)
    {
        if (args.Handled || args.User != _playerManager.LocalEntity || !CraftingEnabled ||
            !Shortcuts.TryGetValue(stack.StackTypeId.Id, out var recipes))
            return;

        args.Handled = true;
        args.ApplyDelay = false;
        if (!_timing.IsFirstTimePredicted)
            return;

        _materialMenu?.Close();
        var options = new List<RadialMenuOptionBase>(recipes.Length);
        foreach (var id in recipes)
        {
            if (!PrototypeManager.TryIndex<ConstructionPrototype>(id, out var recipe) ||
                !Available(recipe, args.User) || !TryGetRecipePrototype(id, out var targetId) ||
                !PrototypeManager.TryIndex<EntityPrototype>(targetId, out var target))
                continue;

            options.Add(new RadialMenuActionOption<ConstructionPrototype>(r => ChooseRecipe(uid, r), recipe)
            {
                ToolTip = recipe.Name ?? target.Name,
                IconSpecifier = RadialMenuIconSpecifier.With(new EntProtoId(targetId)),
            });
        }

        if (options.Count == 0)
            return;

        _materialMenu = new SimpleRadialMenu();
        _materialMenu.SetButtons(options);
        _materialMenu.OnClose += () => _materialMenu = null;
        _materialMenu.OpenOverMouseScreenPosition();
    }

    private bool Available(ConstructionPrototype recipe, EntityUid player, bool allowLayer = false) =>
        (!recipe.Hide || allowLayer) && !recipe.Abstract && !_whitelists.IsWhitelistFail(recipe.EntityWhitelist, player);

    private bool CanUseRecipe(ConstructionPrototype recipe, bool notify, bool allowLayer = false)
    {
        if (!CraftingEnabled || _playerManager.LocalEntity is not { } user || !Available(recipe, user, allowLayer))
            return false;

        var attempt = new ConstructAttemptEvent(recipe.ID, notify);
        RaiseLocalEvent(user, ref attempt);
        return !attempt.Cancelled;
    }

    private void ChooseRecipe(EntityUid material, ConstructionPrototype recipe)
    {
        if (_playerManager.LocalEntity is not { } user ||
            !_hands.TryGetActiveItem(user, out var held) || held != material || !CanUseRecipe(recipe, true))
            return;

        if (recipe.Type == ConstructionType.Item)
            TryStartItemConstruction(recipe.ID);
        else
            _placement.BeginPlacing(new PlacementInformation { PlacementOption = recipe.PlacementMode },
                new ConstructionPlacementHijack(this, recipe));
    }
}
