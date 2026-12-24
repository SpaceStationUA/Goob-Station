// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Humanoid;
using Content.Server.Popups;
using Content.Server.Preferences.Managers;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction.Events;
using Content.Shared.Preferences;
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
}

public sealed class PirateBitrunnerProfileSystem : EntitySystem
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
        selected.User = player.UserId;
        selected.Disk = ent.Owner;
        selected.Slot = next;
        var message = Loc.GetString("pirate-bitrunner-profile-selected", ("name", profile.Name));
        _popup.PopupEntity(message, args.User, Filter.SinglePlayer(player), recordReplay: false);
    }

    public void ApplyAppearance(EntityUid user, EntityUid avatar)
    {
        if (!TryComp<PirateBitrunnerProfileSelectionComponent>(user, out var selected) ||
            !TryComp<ActorComponent>(user, out var actor) || selected.User != actor.PlayerSession.UserId ||
            !HasComp<PirateBitrunnerProfileDiskComponent>(selected.Disk) || !_transform.ContainsEntity(user, selected.Disk) ||
            !_preferences.TryGetCachedPreferences(selected.User, out var preferences) ||
            !preferences.Characters.TryGetValue(selected.Slot, out var slot) || slot is not HumanoidCharacterProfile saved ||
            !TryComp<HumanoidAppearanceComponent>(avatar, out var body))
            return;

        // Pirate: keep the simulated body's species, size and voice. Never load the character's
        // name, equipment, traits, or job into a domain, even for species that need special gear.
        var appearance = new HumanoidCharacterProfile()
            .WithSex(saved.Sex == Sex.Unsexed ? body.Sex : saved.Sex)
            .WithGender(body.Gender)
            .WithHeight(body.Height)
            .WithWidth(body.Width);
        appearance.Species = body.Species;
        appearance.BarkVoice = body.BarkVoice;
        appearance.Age = body.Age;
        appearance.Name = string.Empty;
        // Species validation can recolor markings in place. A shallow copy still shares them with the cache.
        var visuals = saved.Appearance.WithMarkings(saved.Appearance.Markings.ConvertAll(marking => new Marking(marking)));
        appearance.Appearance = HumanoidCharacterAppearance.EnsureValid(visuals, body.Species, appearance.Sex);
        _humanoid.LoadProfileForPlayer(avatar, appearance, actor.PlayerSession.Name, body);
    }
}
