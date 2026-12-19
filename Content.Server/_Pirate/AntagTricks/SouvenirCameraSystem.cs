// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server._Pirate.Photo;
using Content.Shared.Charges.Components;
using Content.Shared.Charges.Systems;
using Content.Shared.Examine;
using Content.Shared.Flash;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Verbs;

namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class SouvenirCameraComponent : Component
{
    public bool Enabled;
}

public sealed class SouvenirCameraSystem : EntitySystem
{
    [Dependency] private readonly SharedChargesSystem _charges = default!;
    [Dependency] private readonly SharedFlashSystem _flash = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SouvenirCameraComponent, GetVerbsEvent<AlternativeVerb>>(OnVerb);
        SubscribeLocalEvent<SouvenirCameraComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<PhotoCameraTakeImageEvent>(OnPrinted);
    }

    private void OnVerb(Entity<SouvenirCameraComponent> camera, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !_hands.IsHolding(user, camera))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(camera.Comp.Enabled ? "pirate-camera-flash-disable" : "pirate-camera-flash-enable"),
            Act = () =>
            {
                if (_hands.IsHolding(user, camera))
                    camera.Comp.Enabled = !camera.Comp.Enabled;
            },
        });
    }

    private void OnExamine(Entity<SouvenirCameraComponent> camera, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString(camera.Comp.Enabled ? "pirate-camera-flash-armed" : "pirate-camera-flash-off"));
    }

    private void OnPrinted(PhotoCameraTakeImageEvent args)
    {
        // Only the server's successful film consumption and print can trigger the flash.
        if (!TryComp<SouvenirCameraComponent>(args.Camera, out var camera) || !camera.Enabled ||
            !_hands.IsHolding(args.User, args.Camera) ||
            !TryComp<LimitedChargesComponent>(args.Camera, out var charges) ||
            !_charges.TryUseCharge((args.Camera, charges)))
            return;

        _flash.FlashArea(args.Camera, args.User, 7f, TimeSpan.FromSeconds(2), displayPopup: true);
    }
}
