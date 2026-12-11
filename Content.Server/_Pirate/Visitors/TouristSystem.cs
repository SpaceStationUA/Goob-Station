// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from https://github.com/impstation/imp-station-14/tree/95948b573ae926cfb5a98498100d8f0d3d704fb8

using Content.Server.Flash;
using Content.Server.Objectives.Systems;
using Content.Shared._Pirate.Visitors;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Paper;
using Content.Shared.Roles.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Visitors;

[RegisterComponent]
public sealed partial class TouristRoleComponent : BaseMindRoleComponent;

[RegisterComponent]
public sealed partial class StampedPapersConditionComponent : Component;

[RegisterComponent]
public sealed partial class TouristPhotosConditionComponent : Component
{
    [DataField(required: true)]
    public HashSet<EntProtoId> TargetPrototypes = new();

    [DataField]
    public HashSet<EntityUid> Photographed = new();
}

[RegisterComponent]
public sealed partial class TouristCameraComponent : Component
{
    [DataField]
    public float Range = 7f;

    [DataField]
    public float DoAfterDuration = 2f;

    [DataField]
    public TimeSpan AoeFlashDuration = TimeSpan.FromSeconds(2);

    [DataField]
    public float SlowTo = 0.5f;

    [DataField]
    public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Weapons/flash.ogg")
    {
        Params = AudioParams.Default.WithVolume(1f).WithMaxDistance(3f),
    };

    public bool Flashing;
}

public sealed class TouristSystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly FlashSystem _flash = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly NumberObjectiveSystem _number = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TouristCameraComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<TouristCameraComponent, TouristCameraDoAfterEvent>(OnPhoto);
        SubscribeLocalEvent<TouristPhotosConditionComponent, ObjectiveGetProgressEvent>(OnPhotoProgress);
        SubscribeLocalEvent<StampedPapersConditionComponent, ObjectiveGetProgressEvent>(OnStampProgress);
    }

    private void OnUse(EntityUid uid, TouristCameraComponent camera, UseInHandEvent args)
    {
        if (args.Handled || camera.Flashing)
            return;

        args.Handled = true;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, camera.DoAfterDuration,
            new TouristCameraDoAfterEvent(), uid, target: uid, used: uid)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
        });
    }

    private void OnPhoto(EntityUid uid, TouristCameraComponent camera, TouristCameraDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || camera.Flashing || !_hands.IsHolding(args.User, uid))
            return;

        args.Handled = true;
        camera.Flashing = true;
        _audio.PlayPvs(camera.Sound, uid);
        _appearance.SetData(uid, TouristCameraVisuals.Flashing, true);
        Timer.Spawn(400, () =>
        {
            if (TerminatingOrDeleted(uid))
                return;

            camera.Flashing = false;
            _appearance.SetData(uid, TouristCameraVisuals.Flashing, false);
        });

        _flash.FlashArea(uid, args.User, camera.Range, camera.AoeFlashDuration, camera.SlowTo, displayPopup: true);
        if (!_mind.TryGetMind(args.User, out _, out var mind))
            return;

        var position = _transform.GetMapCoordinates(uid);
        HashSet<EntityUid>? nearby = null;
        foreach (var objective in mind.Objectives)
        {
            if (!TryComp<TouristPhotosConditionComponent>(objective, out var photos))
                continue;

            nearby ??= _lookup.GetEntitiesInRange(position, camera.Range);
            foreach (var target in nearby)
            {
                if (MetaData(target).EntityPrototype is not { } prototype
                    || !photos.TargetPrototypes.Contains(prototype.ID)
                    || photos.Photographed.Contains(target))
                    continue;

                if (IsVisibleToCamera(args.User, target) && _examine.InRangeUnOccluded(target, position, camera.Range))
                    photos.Photographed.Add(target);
            }
        }
    }

    private bool IsVisibleToCamera(EntityUid user, EntityUid target)
    {
        // Visible equipment shares its wearer's visibility, including inside a locker.
        if (_container.TryGetContainingContainer(target, out var container))
        {
            if (_inventory.TryGetContainingSlot(target, out var slot))
            {
                if (slot.StripHidden || (slot.SlotFlags & SlotFlags.POCKET) != 0)
                    return false;

                target = container.Owner;
            }
            else if (_hands.IsHolding(container.Owner, target))
                target = container.Owner;
        }

        return _container.IsInSameOrTransparentContainer(user, target);
    }

    private void OnPhotoProgress(Entity<TouristPhotosConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = Math.Min(1f, ent.Comp.Photographed.Count / (float) Math.Max(1, _number.GetTarget(ent)));
    }

    private void OnStampProgress(Entity<StampedPapersConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        if (!TryComp<ContainerManagerComponent>(args.Mind.OwnedEntity, out var inventory))
            return;

        var containers = new Stack<ContainerManagerComponent>();
        var stamps = new HashSet<StampDisplayInfo>();
        containers.Push(inventory);
        while (containers.TryPop(out var current))
        {
            foreach (var container in current.Containers.Values)
            {
                foreach (var item in container.ContainedEntities)
                {
                    if (TryComp<PaperComponent>(item, out var paper))
                        stamps.UnionWith(paper.StampedBy);

                    if (TryComp<ContainerManagerComponent>(item, out var contents))
                        containers.Push(contents);
                }
            }
        }

        args.Progress = Math.Min(1f, stamps.Count / (float) Math.Max(1, _number.GetTarget(ent)));
    }
}
