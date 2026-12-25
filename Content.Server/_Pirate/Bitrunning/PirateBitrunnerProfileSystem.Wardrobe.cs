// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Implants;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Buckle.Components;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Examine;
using Content.Shared.Implants;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunnerProfileWardrobeComponent : Component
{
    public ProtoId<ChameleonOutfitPrototype>? Outfit;
    public bool Scan;
    public TimeSpan NextScan;
}

public sealed partial class PirateBitrunnerProfileSystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly ChameleonControllerSystem _outfits = default!;

    private static readonly string[] VisualSlots = ["jumpsuit", "shoes", "head", "back"];
    private static readonly ProtoId<ChameleonOutfitPrototype> DefaultOutfit = "BitrunnerChameleonOutfit";

    private void InitializeWardrobe()
    {
        SubscribeLocalEvent<PirateNetpodComponent, GetVerbsEvent<AlternativeVerb>>(OnScanVerb);
        SubscribeLocalEvent<PirateNetpodComponent, GetVerbsEvent<Verb>>(OnOutfitVerbs);
        SubscribeLocalEvent<PirateNetpodComponent, ExaminedEvent>(OnPodExamined);
    }

    private bool CanConfigurePod(Entity<PirateNetpodComponent> pod)
        => !TerminatingOrDeleted(pod.Owner) && pod.Comp.Occupant == null && pod.Comp.IsOpen &&
           this.IsPowered(pod.Owner, EntityManager);

    private void OnScanVerb(Entity<PirateNetpodComponent> pod, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !CanConfigurePod(pod))
            return;

        var user = args.User;
        var scan = TryComp<PirateBitrunnerProfileWardrobeComponent>(pod, out var wardrobe) && wardrobe.Scan;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(scan ? "pirate-bitrunner-profile-disable-scan" : "pirate-bitrunner-profile-enable-scan"),
            Act = () =>
            {
                if (!CanConfigurePod(pod))
                    return;

                var settings = EnsureComp<PirateBitrunnerProfileWardrobeComponent>(pod);
                if (_timing.CurTime < settings.NextScan)
                    return;

                settings.NextScan = _timing.CurTime + TimeSpan.FromMilliseconds(500);
                settings.Scan = !settings.Scan;
                _popup.PopupEntity(ScanStatus(settings.Scan), pod.Owner, user);
            },
        });
    }

    private string ScanStatus(bool enabled) => Loc.GetString(enabled
        ? "pirate-bitrunner-profile-scan-enabled"
        : "pirate-bitrunner-profile-scan-disabled");

    private void OnPodExamined(Entity<PirateNetpodComponent> pod, ref ExaminedEvent args)
    {
        TryComp<PirateBitrunnerProfileWardrobeComponent>(pod, out var settings);
        args.PushMarkup(ScanStatus(settings?.Scan == true));
        if (_prototypes.TryIndex(settings?.Outfit ?? DefaultOutfit, out var outfit) &&
            _prototypes.Resolve(outfit.Job, out JobPrototype? job))
            args.PushMarkup(Loc.GetString("pirate-bitrunner-profile-outfit", ("job", job.LocalizedName)));
    }

    // The existing job outfit catalog provides a server-side allowlist. No entity ID comes from the player.
    private void OnOutfitVerbs(Entity<PirateNetpodComponent> pod, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !CanConfigurePod(pod))
            return;

        var user = args.User;
        var category = new VerbCategory("pirate-bitrunner-profile-wardrobe", null);
        foreach (var outfit in _prototypes.EnumeratePrototypes<ChameleonOutfitPrototype>())
        {
            if (!_prototypes.Resolve(outfit.Job, out JobPrototype? job) || !job.SetPreference)
                continue;

            args.Verbs.Add(new Verb
            {
                Category = category,
                Text = job.LocalizedName,
                Act = () =>
                {
                    if (!CanConfigurePod(pod))
                        return;

                    EnsureComp<PirateBitrunnerProfileWardrobeComponent>(pod).Outfit = outfit.ID;
                    _popup.PopupEntity(Loc.GetString("pirate-bitrunner-profile-outfit", ("job", job.LocalizedName)),
                        pod.Owner, user);
                },
            });
        }
    }

    private PirateBitrunnerProfileWardrobeComponent? GetWardrobe(EntityUid user)
        => TryComp<BuckleComponent>(user, out var buckle) && buckle.BuckledTo is { } pod &&
           TryComp<PirateBitrunnerProfileWardrobeComponent>(pod, out var settings) ? settings : null;

    public void ApplyWardrobe(EntityUid user, EntityUid avatar, string gear)
    {
        // Preserve the host's mandatory environment gear in domains with a forced outfit.
        if (gear != "PirateBitrunnerAvatarGear")
            return;

        var outfitId = GetWardrobe(user)?.Outfit ?? DefaultOutfit;
        var profile = SavedProfile(user, requireLoadout: true);
        if ((outfitId == DefaultOutfit && profile == null) ||
            !_prototypes.TryIndex(outfitId, out var outfit) ||
            !_prototypes.Resolve(outfit.Job, out JobPrototype? job) || !job.SetPreference)
            return;

        var role = LoadoutSystem.GetJobPrototype(job.ID);
        RoleLoadout? saved = null;
        RoleLoadout? defaults = null;
        if (_prototypes.HasIndex<RoleLoadoutPrototype>(role))
        {
            profile?.Loadouts.TryGetValue(role, out saved);
            defaults = new RoleLoadout(role);
            defaults.SetDefault(profile ?? new HumanoidCharacterProfile(), null, _prototypes);
        }

        _prototypes.Resolve(job.StartingGear, out StartingGearPrototype? startingGear);
        _prototypes.Resolve(outfit.StartingGear, out StartingGearPrototype? outfitGear);
        foreach (var slot in VisualSlots)
        {
            // Never spawn the selected job's real equipment, cards, weapons or backpack contents.
            var skin = _outfits.GetGearForSlot(outfit, saved, defaults, startingGear, outfitGear, slot);
            if (string.IsNullOrEmpty(skin) || !_prototypes.TryIndex<EntityPrototype>(skin, out var prototype) ||
                !prototype.TryGetComponent(out ClothingComponent? _, EntityManager.ComponentFactory) ||
                !_inventory.TryGetSlotEntity(avatar, slot, out var item) || !HasComp<ClothingComponent>(item.Value) ||
                Prototype(item.Value)?.ID == skin)
                continue;

            var visual = EnsureComp<PirateBitrunnerProfileVisualComponent>(item.Value);
            visual.Clothing = skin;
            Dirty(item.Value, visual);
        }
    }
}
