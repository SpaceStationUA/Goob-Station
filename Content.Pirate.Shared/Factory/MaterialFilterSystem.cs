// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Factory.Filters;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using Content.Shared.Materials;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.Factory;

/// <summary>Trauma Station material filter for the existing factory filter slots.</summary>
public sealed class MaterialFilterSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<MaterialFilterComponent>(MaterialFilterUiKey.Key, subs =>
        {
            subs.Event<MaterialFilterInvertMessage>(OnInvert);
            subs.Event<MaterialFilterToggleMessage>(OnToggle);
        });
        SubscribeLocalEvent<MaterialFilterComponent, AutomationFilterEvent>(OnFilter);
        SubscribeLocalEvent<MaterialFilterComponent, ExaminedEvent>(OnExamined);
    }

    private void OnInvert(Entity<MaterialFilterComponent> ent, ref MaterialFilterInvertMessage args)
    {
        ent.Comp.Inverted = !ent.Comp.Inverted;
        DirtyField(ent, ent.Comp, nameof(MaterialFilterComponent.Inverted));
    }

    private void OnToggle(Entity<MaterialFilterComponent> ent, ref MaterialFilterToggleMessage args)
    {
        if (!_prototypes.HasIndex(args.Material))
            return;

        if (!ent.Comp.Whitelist.Add(args.Material))
            ent.Comp.Whitelist.Remove(args.Material);

        DirtyField(ent, ent.Comp, nameof(MaterialFilterComponent.Whitelist));
    }

    private void OnFilter(Entity<MaterialFilterComponent> ent, ref AutomationFilterEvent args)
    {
        // Products also have a composition. Only raw stock counts as material.
        var matched = HasComp<MaterialComponent>(args.Item)
            && TryComp<PhysicalCompositionComponent>(args.Item, out var composition)
            && (ent.Comp.Whitelist.Count == 0 || ent.Comp.Whitelist.Overlaps(composition.MaterialComposition.Keys));
        args.Allowed = matched ^ ent.Comp.Inverted;
    }

    private void OnExamined(Entity<MaterialFilterComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var materials = ent.Comp.Whitelist;
        string list;
        if (materials.Count == 0)
            list = Loc.GetString("material-filter-all");
        else if (materials.Count > 5)
            list = Loc.GetString("material-filter-count", ("count", materials.Count));
        else
        {
            var names = new List<string>();
            foreach (var material in materials)
                names.Add(Loc.GetString(_prototypes.Index(material).Name));

            list = ContentLocalizationManager.FormatList(names);
        }

        args.PushMarkup(Loc.GetString(ent.Comp.Inverted ? "material-filter-blocked" : "material-filter-allowed", ("list", list)));
    }
}
