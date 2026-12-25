using Content.Shared.Humanoid;
using Content.Shared.Rejuvenate;
using Content.Shared.Shadowkin;
using Content.Shared._DV.Psionics.Components;
using Content.Shared._DV.Psionics.Events;

namespace Content.Server.Shadowkin;

public sealed class ShadowkinSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ShadowkinComponent, PsionicMindBrokenEvent>(OnMindbreak);
        SubscribeLocalEvent<ShadowkinComponent, MindBrokenAddedEvent>(OnMindBrokenAdded);
        SubscribeLocalEvent<ShadowkinComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<ShadowkinComponent, EyeColorInitEvent>(OnEyeColorChange);
        SubscribeLocalEvent<ShadowkinComponent, MindBrokenRemovedEvent>(OnMindBrokenRemoved);
    }

    private void OnEyeColorChange(Entity<ShadowkinComponent> ent, ref EyeColorInitEvent args)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return;

        if (HasComp<MindBrokenComponent>(ent))
        {
            // Remember the real eye color, but never capture the mindbroken black as the original.
            if (!ent.Comp.EyeColorCaptured || humanoid.EyeColor != ent.Comp.BlackEyeColor)
            {
                ent.Comp.OldEyeColor = humanoid.EyeColor;
                ent.Comp.EyeColorCaptured = true;
            }

            if (humanoid.EyeColor != ent.Comp.BlackEyeColor)
                humanoid.EyeColor = ent.Comp.BlackEyeColor;

            Dirty(ent, humanoid);
            return;
        }

        if (!ent.Comp.EyeColorCaptured || humanoid.EyeColor != ent.Comp.OldEyeColor)
        {
            ent.Comp.OldEyeColor = humanoid.EyeColor;
            ent.Comp.EyeColorCaptured = true;
            Dirty(ent, humanoid);
        }
    }

    private void OnMindBrokenRemoved(Entity<ShadowkinComponent> ent, ref MindBrokenRemovedEvent args)
    {
        if (!TerminatingOrDeleted(ent))
            RestoreEyes(ent.Owner);
    }

    public void RestoreEyes(EntityUid uid)
    {
        if (!TryComp<ShadowkinComponent>(uid, out var comp)
            || !TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return;

        if (!comp.EyeColorCaptured || humanoid.EyeColor != comp.BlackEyeColor)
            return;

        humanoid.EyeColor = comp.OldEyeColor;
        Dirty(uid, humanoid);
    }

    private void OnMindbreak(Entity<ShadowkinComponent> ent, ref PsionicMindBrokenEvent args)
    {
        SetBlackEyes(ent, ent.Comp);
    }

    private void OnMindBrokenAdded(Entity<ShadowkinComponent> ent, ref MindBrokenAddedEvent args)
    {
        SetBlackEyes(ent, ent.Comp);
    }

    private void OnRejuvenate(Entity<ShadowkinComponent> ent, ref RejuvenateEvent args)
    {
        // Permanently mindbroken shadowkin keep their black eyes forever - an admin heal
        // must not undo the mindbroken look. Everything else (desc, components) stays.
        if (HasComp<MindBrokenComponent>(ent))
        {
            SetBlackEyes(ent, ent.Comp);
            return;
        }

        if (ent.Comp.EyeColorCaptured && TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
        {
            humanoid.EyeColor = ent.Comp.OldEyeColor;
            Dirty(ent, humanoid);
        }
    }

    /// <summary>
    /// Turns the shadowkin's eyes permanently black, remembering their original color.
    /// </summary>
    private void SetBlackEyes(Entity<ShadowkinComponent> ent, ShadowkinComponent component,
        HumanoidAppearanceComponent? humanoid = null)
    {
        if (!Resolve(ent, ref humanoid, false))
            return;

        // Remember the real eye color, but never capture the mindbroken black as the original.
        if (!component.EyeColorCaptured || humanoid.EyeColor != component.BlackEyeColor)
        {
            component.OldEyeColor = humanoid.EyeColor;
            component.EyeColorCaptured = true;
        }

        if (humanoid.EyeColor != component.BlackEyeColor)
        {
            humanoid.EyeColor = component.BlackEyeColor;
            Dirty(ent, humanoid);
        }
    }
}
