// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from https://github.com/DeltaV-Station/Delta-v/pull/6580

using System.Linq;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Paper;
using Content.Shared.Verbs;
using Robust.Shared.Utility;

namespace Content.Pirate.Shared.Clothing.Lanyards;

public sealed class LanyardSystem : EntitySystem
{
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LanyardComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<LanyardComponent, InventoryRelayedEvent<ExaminedEvent>>(OnWearerExamined);
        // Pirate: inventory doesn't relay examine verbs. Only inspect visible neck slots.
        SubscribeLocalEvent<InventoryComponent, GetVerbsEvent<ExamineVerb>>(OnGetExamineVerbs);
    }

    private void OnExamined(Entity<LanyardComponent> lanyard, ref ExaminedEvent args)
    {
        using (args.PushGroup(nameof(LanyardComponent)))
        {
            var paper = GetPaper(lanyard);
            args.PushMarkup(GetStatus(paper, args, "item"));

            if (!args.IsInDetailsRange || paper == null || !HasTextOrStamps(paper))
                return;

            args.PushMarkup(Loc.GetString("comp-lanyard-examine-text"));
            args.PushMessage(GetText(paper));
        }
    }

    private void OnWearerExamined(Entity<LanyardComponent> lanyard, ref InventoryRelayedEvent<ExaminedEvent> args)
    {
        args.Args.PushMarkup(GetStatus(GetPaper(lanyard), args.Args, "wearing"));
    }

    private void OnGetExamineVerbs(Entity<InventoryComponent> wearer, ref GetVerbsEvent<ExamineVerb> args)
    {
        if (GetWornLanyard(wearer.Comp) is not { } lanyard ||
            !HasTextOrStamps(GetPaper(lanyard)))
            return;

        var user = args.User;
        var inRange = _examine.IsInDetailsRange(user, wearer.Owner);
        args.Verbs.Add(new ExamineVerb
        {
            Act = () => ReadLanyard(user, wearer.Owner, lanyard.Owner),
            Text = Loc.GetString("comp-lanyard-verb-read"),
            Category = VerbCategory.Examine,
            Disabled = !inRange,
            Message = inRange ? null : Loc.GetString("comp-lanyard-verb-read-out-of-range"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/vv.svg.192dpi.png")),
        });
    }

    private void ReadLanyard(EntityUid user, EntityUid wearer, EntityUid item)
    {
        // The wearer may have moved, removed the lanyard or changed the paper since examination.
        if (!_examine.CanExamine(user, wearer) || !_examine.IsInDetailsRange(user, wearer) ||
            !TryComp<InventoryComponent>(wearer, out var inventory) ||
            GetWornLanyard(inventory) is not { } lanyard || lanyard.Owner != item ||
            GetPaper(lanyard) is not { } paper || !HasTextOrStamps(paper))
            return;

        _examine.SendExamineTooltip(user, item, GetText(paper), false, false);
    }

    private Entity<LanyardComponent>? GetWornLanyard(InventoryComponent inventory)
    {
        var slots = new InventorySystem.InventorySlotEnumerator(inventory, SlotFlags.NECK);
        while (slots.NextItem(out var item, out var slot))
        {
            if (!slot.StripHidden && (slot.SlotFlags & SlotFlags.POCKET) == 0 &&
                TryComp<LanyardComponent>(item, out var lanyard))
                return new Entity<LanyardComponent>(item, lanyard);
        }

        return null;
    }

    private PaperComponent? GetPaper(Entity<LanyardComponent> lanyard)
    {
        var item = _itemSlots.GetItemOrNull(lanyard.Owner, lanyard.Comp.SlotName);
        return TryComp<PaperComponent>(item, out var paper) ? paper : null;
    }

    private static bool HasTextOrStamps(PaperComponent? paper)
        => paper != null && (paper.StampedBy.Count > 0 || !string.IsNullOrWhiteSpace(paper.Content));

    private string GetStatus(PaperComponent? paper, ExaminedEvent args, string state)
    {
        var status = paper == null ? "empty"
            : !args.IsInDetailsRange ? "too-far"
            : !HasTextOrStamps(paper) ? "blank"
            : "written";

        return Loc.GetString($"comp-lanyard-{state}-examine-{status}",
            ("examined", Identity.Entity(args.Examined, EntityManager)));
    }

    private FormattedMessage GetText(PaperComponent paper)
    {
        var message = new FormattedMessage();
        var hasText = !string.IsNullOrWhiteSpace(paper.Content);
        if (hasText)
            message.AddMarkupPermissive(paper.Content.TrimEnd());
        if (paper.StampedBy.Count == 0)
            return message;

        // Pirate: signatures contain plain names alongside localized stamp keys.
        var stamps = string.Join(", ", paper.StampedBy.Select(s =>
            Loc.TryGetString(s.StampedName, out var name) ? name : s.StampedName));
        if (hasText)
            message.PushNewline();
        message.AddText(Loc.GetString("comp-lanyard-examine-detail-stamped-by", ("stamps", stamps)));
        return message;
    }
}
