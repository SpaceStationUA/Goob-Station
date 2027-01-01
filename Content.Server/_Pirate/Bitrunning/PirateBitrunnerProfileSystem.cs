// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Humanoid;
using Content.Server.Popups;
using Content.Server.Preferences.Managers;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction.Events;
using Content.Shared.Preferences;
using Content.Shared.Verbs;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Bitrunning;

// Only the operator's body remembers the selection. Trading the disk never shares a profile.
[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunnerProfileSelectionComponent : Component
{
    public NetUserId User;
    public EntityUid Disk;
    public int Slot;
    public bool IncludeLoadout;
}

public sealed partial class PirateBitrunnerProfileSystem : EntitySystem
{
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunnerProfileDiskComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<PirateBitrunnerProfileDiskComponent, GetVerbsEvent<AlternativeVerb>>(OnLoadoutVerb);
        SubscribeLocalEvent<PirateBitrunnerProfileDiskComponent, ExaminedEvent>(OnDiskExamined);
        InitializeWardrobe();
    }

    private void OnUse(Entity<PirateBitrunnerProfileDiskComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !_hands.IsHolding(args.User, ent.Owner) || !TryComp<ActorComponent>(args.User, out var actor))
            return;

        args.Handled = true;
        var player = actor.PlayerSession;
        if (!_preferences.TryGetCachedPreferences(player.UserId, out var preferences))
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-profile-unavailable"), args.User, player);
            return;
        }

        var current = TryComp<PirateBitrunnerProfileSelectionComponent>(args.User, out var selected)
            && selected.User == player.UserId && selected.Disk == ent.Owner ? selected.Slot : -1;

        // Character slots can be sparse. After the last saved profile, revert to the default avatar.
        var next = int.MaxValue;
        HumanoidCharacterProfile? profile = null;
        foreach (var (slot, character) in preferences.Characters)
        {
            if (slot <= current || slot >= next || character is not HumanoidCharacterProfile humanoid)
                continue;

            next = slot;
            profile = humanoid;
        }

        if (profile == null)
        {
            RemComp<PirateBitrunnerProfileSelectionComponent>(args.User);
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-profile-reset"), args.User, player);
            return;
        }

        selected = EnsureComp<PirateBitrunnerProfileSelectionComponent>(args.User);
        if (selected.Disk != ent.Owner || selected.User != player.UserId)
            selected.IncludeLoadout = false;

        selected.User = player.UserId;
        selected.Disk = ent.Owner;
        selected.Slot = next;
        var message = Loc.GetString("pirate-bitrunner-profile-selected", ("name", profile.Name));
        _popup.PopupEntity(message, args.User, Filter.SinglePlayer(player), recordReplay: false);
    }

    private bool CanConfigureDisk(EntityUid user, EntityUid disk, out PirateBitrunnerProfileSelectionComponent selection)
    {
        selection = default!;
        if (!TryComp<PirateBitrunnerProfileSelectionComponent>(user, out var selected) || selected.Disk != disk ||
            !TryComp<ActorComponent>(user, out var actor) || actor.PlayerSession.UserId != selected.User ||
            !_transform.ContainsEntity(user, disk))
            return false;

        selection = selected;
        return true;
    }

    private void OnLoadoutVerb(Entity<PirateBitrunnerProfileDiskComponent> disk, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanConfigureDisk(user, disk.Owner, out var selected))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(selected.IncludeLoadout
                ? "pirate-bitrunner-profile-disable-loadout"
                : "pirate-bitrunner-profile-enable-loadout"),
            Act = () =>
            {
                if (!CanConfigureDisk(user, disk.Owner, out var current))
                    return;

                current.IncludeLoadout = !current.IncludeLoadout;
                _popup.PopupEntity(LoadoutStatus(current), disk.Owner, user);
            },
        });
    }

    private void OnDiskExamined(Entity<PirateBitrunnerProfileDiskComponent> disk, ref ExaminedEvent args)
    {
        if (CanConfigureDisk(args.Examiner, disk.Owner, out var selected))
            args.PushMarkup(LoadoutStatus(selected));
    }

    private string LoadoutStatus(PirateBitrunnerProfileSelectionComponent selected)
        => Loc.GetString(selected.IncludeLoadout
            ? "pirate-bitrunner-profile-loadout-enabled"
            : "pirate-bitrunner-profile-loadout-disabled");

    private HumanoidCharacterProfile? SavedProfile(EntityUid user, bool requireLoadout = false)
    {
        if (!TryComp<PirateBitrunnerProfileSelectionComponent>(user, out var selected) ||
            (requireLoadout && !selected.IncludeLoadout) || !HasComp<PirateBitrunnerProfileDiskComponent>(selected.Disk) ||
            !CanConfigureDisk(user, selected.Disk, out _) ||
            !_preferences.TryGetCachedPreferences(selected.User, out var preferences) ||
            !preferences.Characters.TryGetValue(selected.Slot, out var slot))
            return null;

        return slot as HumanoidCharacterProfile;
    }

    public void ApplyAppearance(EntityUid user, EntityUid avatar)
    {
        if (!TryComp<HumanoidAppearanceComponent>(avatar, out var body) ||
            !TryComp<ActorComponent>(user, out var actor))
            return;

        HumanoidCharacterAppearance visuals;
        Sex sex;
        Gender gender;
        if (GetWardrobe(user)?.Scan == true && TryComp<HumanoidAppearanceComponent>(user, out var scanned))
        {
            visuals = ScanAppearance(scanned);
            sex = scanned.Sex;
            gender = body.Gender;
        }
        else if (SavedProfile(user) is { } saved)
        {
            // Species validation can recolor markings in place. Never modify the cached profile.
            visuals = saved.Appearance.WithMarkings(saved.Appearance.Markings.ConvertAll(marking => new Marking(marking)));
            sex = saved.Sex;
            gender = body.Gender;
        }
        else
        {
            // Pirate: a runner without a selected profile gets a random appearance.
            var random = HumanoidCharacterProfile.RandomWithSpecies(body.Species);
            visuals = random.Appearance;
            sex = random.Sex;
            gender = random.Gender;
        }

        // The simulated body keeps its species and size. A drawn appearance does not need life support.
        var appearance = new HumanoidCharacterProfile()
            .WithSex(sex == Sex.Unsexed ? body.Sex : sex)
            .WithGender(gender)
            .WithHeight(body.Height)
            .WithWidth(body.Width);
        appearance.Species = body.Species;
        appearance.BarkVoice = body.BarkVoice;
        appearance.Age = body.Age;
        appearance.Name = string.Empty;
        appearance.Appearance = HumanoidCharacterAppearance.EnsureValid(visuals, body.Species, appearance.Sex);
        _humanoid.LoadProfileForPlayer(avatar, appearance, actor.PlayerSession.Name, body);
    }

    private static HumanoidCharacterAppearance ScanAppearance(HumanoidAppearanceComponent body)
    {
        var result = HumanoidCharacterAppearance.DefaultWithSpecies(body.Species);
        result.SkinColor = body.SkinColor;
        result.EyeColor = body.EyeColor;
        result.Markings.Clear();
        foreach (var (category, markings) in body.MarkingSet.Markings)
        {
            if (markings.Count == 0)
                continue;

            var first = markings[0];
            if (category == MarkingCategories.Hair)
            {
                result.HairStyleId = first.MarkingId;
                if (first.MarkingColors.Count > 0)
                    result.HairColor = first.MarkingColors[0];
            }
            else if (category == MarkingCategories.FacialHair)
            {
                result.FacialHairStyleId = first.MarkingId;
                if (first.MarkingColors.Count > 0)
                    result.FacialHairColor = first.MarkingColors[0];
            }
            else
                result.Markings.AddRange(markings.ConvertAll(marking => new Marking(marking)));
        }

        return result;
    }
}
