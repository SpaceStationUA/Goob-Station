using Content.Server.Cargo.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Organ;
using Content.Shared.Examine;
using Content.Shared.Shadowkin;
using Content.Shared._DV.Psionics.Components;
using Content.Shared._DV.Psionics.Events;

namespace Content.Server.Shadowkin;

/// <summary>
/// Shadowkin core organs: owner tracking, examine and psionics tied to the core's condition.
/// Ported from Starlight's OrganShadekinCoreComponent handling.
/// </summary>
public sealed class ShadowkinCoreSystem : EntitySystem
{
    [Dependency] private readonly ShadowkinSystem _shadowkin = default!;

    private const float ShadowkinPsionicChance = 0.1f;
    private const string DefaultMindbrokenExamine = "mindbroken-examine";
    private const string ShadowkinMindbrokenExamine = "examine-mindbroken-shadowkin-message";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ShadowkinCoreComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ShadowkinCoreComponent, OrganAddedToBodyEvent>(OnOrganAdded);
        SubscribeLocalEvent<ShadowkinCoreComponent, OrganRemovedFromBodyEvent>(OnOrganRemoved);
        SubscribeLocalEvent<ShadowkinCoreComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<ShadowkinComponent, BeingGibbedEvent>(OnBodyGibbed);
    }

    private void OnStartup(Entity<ShadowkinCoreComponent> ent, ref ComponentStartup args)
    {
        UpdatePrice(ent);
    }

    private void OnOrganAdded(Entity<ShadowkinCoreComponent> ent, ref OrganAddedToBodyEvent args)
    {
        UpdatePrice(ent);
        ApplyCoreState(args.Body, ent.Comp);
    }

    private void OnOrganRemoved(Entity<ShadowkinCoreComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        ent.Comp.Damaged = true;
        Dirty(ent.Owner, ent.Comp);
        UpdatePrice(ent);

        if (!TerminatingOrDeleted(args.OldBody))
            ApplyCoreState(args.OldBody, ent.Comp);
    }

    private void OnBodyGibbed(Entity<ShadowkinComponent> ent, ref BeingGibbedEvent args)
    {
        var query = EntityQueryEnumerator<ShadowkinCoreComponent>();
        while (query.MoveNext(out var uid, out var core))
        {
            if (core.Damaged)
                continue;

            // The core's OrganComponent tracks which body it belonged to (Body while
            // implanted, OriginalBody after removal), so gibbing damages cores that
            // were ever part of this body, including already-ejected ones.
            if (!TryComp<OrganComponent>(uid, out var organ))
                continue;

            var owner = organ.Body ?? organ.OriginalBody;
            if (owner != ent.Owner)
                continue;

            core.Damaged = true;
            Dirty(uid, core);
            UpdatePrice((uid, core));
        }
    }

    private void OnExamined(EntityUid uid, ShadowkinCoreComponent comp, ExaminedEvent args)
    {
        if (comp.Damaged)
            args.PushMarkup(Loc.GetString("shadowkin-core-damaged"));
        else
            args.PushMarkup(Loc.GetString("shadowkin-core-undamaged"));
    }

    /// <summary>
    /// Applies the core's condition to its host: an intact core makes the Shadowkin
    /// psionic, while a damaged core mindbreaks them and turns their eyes black.
    /// </summary>
    private void ApplyCoreState(EntityUid body, ShadowkinCoreComponent core)
    {
        if (TerminatingOrDeleted(body) || !HasComp<ShadowkinComponent>(body))
            return;

        if (core.Damaged)
            MindBreakShadowkin(body);
        else
            AwakenShadowkin(body);
    }

    private void MindBreakShadowkin(EntityUid body)
    {
        if (HasComp<MindBrokenComponent>(body))
            return;

        // Force-strip even innate psionic powers before the mindbroken state is added.
        // We do this directly instead of MakeMindBroken so losing a core does not drain glimmer
        // or show the admin mindbreak popup/stun.
        var ev = new PsionicMindBrokenEvent(force: true);
        RaiseLocalEvent(body, ref ev);

        AddComp<MindBrokenComponent>(body);
    }

    private void AwakenShadowkin(EntityUid body)
    {
        // MindBrokenSystem removes the insulation and assay effects in its shutdown.
        if (HasComp<MindBrokenComponent>(body))
            RemComp<MindBrokenComponent>(body);

        // Potential must exist before Psionic so the faction startup hook sees it.
        var potential = EnsureComp<PotentialPsionicComponent>(body);
        if (potential.SpeciesBonusChance < ShadowkinPsionicChance)
            potential.SpeciesBonusChance = ShadowkinPsionicChance;
        // The component default is the generic description, so a plain null check would
        // never apply the Shadowkin one. Keep an explicitly custom description intact.
        if (potential.MindbrokenExamineDesc is not { } examineDesc
            || examineDesc.Id == DefaultMindbrokenExamine)
        {
            potential.MindbrokenExamineDesc = ShadowkinMindbrokenExamine;
        }

        Dirty(body, potential);

        EnsureComp<PsionicComponent>(body);

        // A healthy core restores the original eye color, even if the body had black
        // eyes without a MindBroken component (e.g. after an admin removed it).
        _shadowkin.RestoreEyes(body);
    }

    private void UpdatePrice(Entity<ShadowkinCoreComponent> ent)
    {
        if (TryComp<StaticPriceComponent>(ent.Owner, out var price))
            price.Price = ent.Comp.Damaged ? ent.Comp.DamagedPrice : ent.Comp.UndamagedPrice;
    }
}
