// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Common.Effects;
using Content.Shared._Pirate.RCD.Components;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.RCD.Systems;

/// <summary>
/// Applies the selected RCD/RPD mode to the shared RCD component and its charge pool.
/// </summary>
public sealed class RCDModeSwitchSystem : EntitySystem
{
    [Dependency] private readonly SharedAppearanceSystem Appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SparksSystem _sparks = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RCDModeSwitchComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RCDModeSwitchComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<RCDModeSwitchComponent, ExaminedEvent>(OnExamine);
    }

    private void OnMapInit(Entity<RCDModeSwitchComponent> ent, ref MapInitEvent args)
    {
        if (!TryComp<RCDComponent>(ent, out var rcd) || ent.Comp.Modes.Count == 0)
            return;

        if (ent.Comp.CurrentMode < 0 || ent.Comp.CurrentMode >= ent.Comp.Modes.Count)
            ent.Comp.CurrentMode = 0;

        ApplyMode(ent.Owner, rcd, ent.Comp, ent.Comp.CurrentMode, false);
    }

    private void OnGetVerbs(Entity<RCDModeSwitchComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Modes.Count < 2)
            return;

        var user = args.User;
        for (var i = 0; i < ent.Comp.Modes.Count; i++)
        {
            var index = i;
            var mode = ent.Comp.Modes[i];
            var modeName = Loc.GetString(mode.Name);

            args.Verbs.Add(new Verb
            {
                Category = VerbCategory.Adjust,
                Text = Loc.GetString("rcd-verb-switch-to-mode", ("mode", modeName)),
                Disabled = index == ent.Comp.CurrentMode,
                Impact = LogImpact.Low,
                Act = () => TrySetMode(ent, index, user),
            });
        }
    }

    private void OnExamine(Entity<RCDModeSwitchComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || ent.Comp.Modes.Count < 2)
            return;

        if (ent.Comp.CurrentMode < 0 || ent.Comp.CurrentMode >= ent.Comp.Modes.Count)
            return;

        args.PushMarkup(Loc.GetString("rcd-component-device-mode",
            ("mode", Loc.GetString(ent.Comp.Modes[ent.Comp.CurrentMode].Name))));
    }

    public bool TrySetMode(Entity<RCDModeSwitchComponent> ent, int index, EntityUid? user = null)
    {
        if (index < 0 || index >= ent.Comp.Modes.Count || index == ent.Comp.CurrentMode)
            return false;

        if (!TryComp<RCDComponent>(ent, out var rcd))
            return false;

        // The radial menu builds its recipe list only when opened.
        _ui.CloseUi(ent.Owner, RcdUiKey.Key);
        ApplyMode(ent.Owner, rcd, ent.Comp, index, true);

        if (user != null)
        {
            var modeName = Loc.GetString(ent.Comp.Modes[index].Name);
            _popup.PopupPredicted(
                Loc.GetString("rcd-component-device-mode-changed", ("mode", modeName)),
                ent,
                user.Value);
            _audio.PlayPredicted(ent.Comp.SwitchSound, ent, user.Value);
        }

        _sparks.DoSparks(Transform(ent).Coordinates, minSparks: 1, maxSparks: 2, playSound: false);
        return true;
    }

    private void ApplyMode(EntityUid uid,
        RCDComponent rcd,
        RCDModeSwitchComponent comp,
        int modeIndex,
        bool saveCurrent)
    {
        if (modeIndex < 0 || modeIndex >= comp.Modes.Count)
            return;

        if (saveCurrent && comp.CurrentMode >= 0 && comp.CurrentMode < comp.Modes.Count)
            comp.LastPrototypes[comp.CurrentMode] = rcd.ProtoId;

        var mode = comp.Modes[modeIndex];
        comp.CurrentMode = modeIndex;
        rcd.IsRpd = mode.IsRpd;
        rcd.AvailablePrototypes = new HashSet<ProtoId<RCDPrototype>>(mode.AvailablePrototypes);

        if (comp.LastPrototypes.TryGetValue(modeIndex, out var last) &&
            mode.AvailablePrototypes.Contains(last))
        {
            rcd.ProtoId = last;
        }
        else if (mode.DefaultPrototype is { } defaultProto &&
                 mode.AvailablePrototypes.Contains(defaultProto))
        {
            rcd.ProtoId = defaultProto;
        }
        else if (mode.AvailablePrototypes.Count > 0)
        {
            rcd.ProtoId = mode.AvailablePrototypes.First();
        }

        Appearance.SetData(uid, RCDModeSwitchVisuals.Mode, modeIndex);
        Dirty(uid, rcd);
        Dirty(uid, comp);
    }
}
