// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Projectiles;
using Content.Server.Popups;
using Content.Shared.Chat;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningDodgeChipComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningDodgeComponent : Component;

public sealed class PirateBitrunningDodgeSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningDodgeChipComponent, UseInHandEvent>(OnInstall);
        SubscribeLocalEvent<PirateBitrunningDodgeComponent, EmoteEvent>(OnEmote);
    }

    private void OnInstall(Entity<PirateBitrunningDodgeChipComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || HasComp<PirateBitrunningDodgeComponent>(args.User) ||
            !HasComp<StaminaComponent>(args.User) || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        args.Handled = true;
        EnsureComp<PirateBitrunningDodgeComponent>(args.User);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-dodge-activated"), args.User, args.User);
        QueueDel(ent.Owner);
    }

    private void OnEmote(Entity<PirateBitrunningDodgeComponent> ent, ref EmoteEvent args)
    {
        // Pirate uses Flip for the taunt. Never replace an existing source of immunity.
        if (args.Emote.ID != "Flip" || !_mobs.IsAlive(ent.Owner) || HasComp<ProjectileImmunityComponent>(ent) ||
            !TryComp<StaminaComponent>(ent, out var stamina) || !_stamina.TryTakeStamina(ent.Owner, 19, stamina))
            return;

        var dodge = EnsureComp<ProjectileImmunityComponent>(ent);
        dodge.ExpireTime = _timing.CurTime + TimeSpan.FromSeconds(1.4);
        Dirty(ent.Owner, dodge);
    }
}
