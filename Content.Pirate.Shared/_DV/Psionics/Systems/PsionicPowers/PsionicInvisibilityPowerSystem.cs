// Delta-V: psionic invisibility for gnomes.

using Content.Shared._DV.Psionics.Components;
using Content.Shared._DV.Psionics.Components.PsionicPowers;
using Content.Shared._DV.Psionics.Events;
using Content.Shared._DV.Psionics.Events.PowerActionEvents;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Damage.Systems;
using Content.Shared.Eye;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Stunnable;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._DV.Psionics.Systems.PsionicPowers;

public sealed class PsionicInvisibilityPowerSystem : BasePsionicPowerSystem<PsionicInvisibilityPowerComponent, PsionicInvisibilityPowerActionEvent>
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly SharedStunSystem _stunSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PsionicInvisibilityUsedComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<PsionicInvisibilityUsedComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PsionicInvisibilityUsedComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<PsionicInvisibilityUsedComponent, DispelledEvent>(OnDispelled);
    }

    protected override void OnPowerUsed(Entity<PsionicInvisibilityPowerComponent> psionic, ref PsionicInvisibilityPowerActionEvent args)
    {
        ToggleInvisibility(args.Performer);
        AfterPowerUsed(psionic, args.Performer);
    }

    private void OnInit(Entity<PsionicInvisibilityUsedComponent> invisible, ref MapInitEvent args)
    {
        if (!HasComp<PsionicallyInvisibleComponent>(invisible))
            invisible.Comp.AppliedInvisibility = AddComp<PsionicallyInvisibleComponent>(invisible);
        if (!HasComp<PacifiedComponent>(invisible))
            invisible.Comp.AppliedPacification = AddComp<PacifiedComponent>(invisible);
        if (!HasComp<StealthComponent>(invisible))
        {
            invisible.Comp.AppliedStealth = AddComp<StealthComponent>(invisible);
            _stealth.SetVisibility(invisible, invisible.Comp.InvisibilityStrength, invisible.Comp.AppliedStealth);
        }

        _audio.PlayPredicted(invisible.Comp.Sound, invisible, invisible);
        if (TryComp<EyeComponent>(invisible, out var eye) &&
            (eye.VisibilityMask & (int) VisibilityFlags.PsionicInvisibility) == 0)
        {
            Psionic.SetCanSeePsionicInvisiblity(invisible, true);
            invisible.Comp.GrantedSight = true;
        }
    }

    private void OnShutdown(Entity<PsionicInvisibilityUsedComponent> invisible, ref ComponentShutdown args)
    {
        if (Terminating(invisible))
            return;

        if (invisible.Comp.AppliedInvisibility is { Deleted: false } effect)
            RemComp(invisible.Owner, effect);
        if (invisible.Comp.AppliedPacification is { Deleted: false } pacified)
            RemComp(invisible.Owner, pacified);
        if (invisible.Comp.AppliedStealth is { Deleted: false } stealth)
            RemComp(invisible.Owner, stealth);
        _audio.PlayPredicted(invisible.Comp.Sound, invisible, invisible);
        if (invisible.Comp.GrantedSight)
            Psionic.SetCanSeePsionicInvisiblity(invisible, false);

        _stunSystem.TryAddParalyzeDuration(invisible, invisible.Comp.StunDuration);
    }

    private void OnDamageChanged(Entity<PsionicInvisibilityUsedComponent> invisible, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        ToggleInvisibility(invisible);
    }

    protected override void OnMindBroken(Entity<PsionicInvisibilityPowerComponent> psionic, ref PsionicMindBrokenEvent args)
    {
        base.OnMindBroken(psionic, ref args);
        // If the mindbreak was successful, remove the invisibility component too.
        if (!psionic.Comp.Deleted)
            return;

        RemComp<PsionicInvisibilityUsedComponent>(psionic);
    }

    private void OnDispelled(Entity<PsionicInvisibilityUsedComponent> invisible, ref DispelledEvent args)
    {
        ToggleInvisibility(invisible);
    }

    private void ToggleInvisibility(EntityUid invisible)
    {
        if (!RemComp<PsionicInvisibilityUsedComponent>(invisible))
            EnsureComp<PsionicInvisibilityUsedComponent>(invisible);
    }
}
