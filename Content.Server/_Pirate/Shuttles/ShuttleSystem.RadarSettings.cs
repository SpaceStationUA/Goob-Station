// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Components;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Emag.Systems;
using Content.Shared.Popups;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Content.Shared.Station.Components;
using Robust.Shared.Audio;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleSystem
{
    [Dependency] private readonly EmagSystem _emag = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly AccessReaderSystem _accessReader = default!;

    private void InitializeRadarSettings()
    {
        SubscribeLocalEvent<IFFConsoleComponent, GotEmaggedEvent>(OnIFFEmagged);
        Subs.BuiEvents<IFFConsoleComponent>(IFFConsoleUiKey.Key, subs =>
        {
            subs.Event<IFFApplyRadarSettingsMessage>(OnIFFApplyRadarSettings);
            subs.Event<IFFShowIFFMessage>(OnIFFShow);
            subs.Event<BoundUIOpenedEvent>(OnIFFOpened);
        });
    }

    private void OnIFFOpened(EntityUid uid, IFFConsoleComponent component, BoundUIOpenedEvent args)
    {
        RefreshIFFConsole(uid, component);
    }

    private void RefreshIFFConsole(EntityUid uid, IFFConsoleComponent component)
    {
        var transform = Transform(uid);
        var grid = transform.Anchored ? transform.GridUid : null;
        TryComp<IFFComponent>(grid, out var iff);
        _uiSystem.SetUiState(uid, IFFConsoleUiKey.Key, new IFFConsoleBoundUserInterfaceState
        {
            AllowedFlags = component.AllowedFlags,
            Flags = iff?.Flags ?? IFFFlags.None,
            Color = iff?.Color ?? IFFComponent.IFFColor,
            Name = grid is { } id ? Name(ResolveLinkedGridForLabel(id)) : null,
        });
    }

    private void OnIFFEmagged(Entity<IFFConsoleComponent> ent, ref GotEmaggedEvent args)
    {
        if (!_emag.CompareFlag(args.Type, EmagType.Interaction) || _emag.CheckFlag(ent, EmagType.Interaction))
            return;

        ent.Comp.AllowedFlags |= IFFFlags.Hide | IFFFlags.HideLabel;
        RefreshIFFConsole(ent, ent.Comp);
        args.Handled = true;
    }

    private IEnumerable<EntityUid> RadarDecks(EntityUid grid)
    {
        yield return grid;
        if (!TryComp<CEZLinkedGridComponent>(grid, out var linked))
            yield break;

        foreach (var (_, peer) in linked.PeerGrids)
        {
            if (peer != grid && Exists(peer))
                yield return peer;
        }
    }

    private void SetRadarVisibility(EntityUid grid, IFFConsoleComponent component, bool show)
    {
        const IFFFlags visibility = IFFFlags.HideLabel | IFFFlags.Hide;
        foreach (var deck in RadarDecks(grid))
        {
            if (show)
                RemoveIFFFlag(deck, visibility);
            else
                AddIFFFlag(deck, component.AllowedFlags & visibility);
        }
    }

    private bool IsStationIFF(EntityUid grid)
    {
        return RadarDecks(grid).Any(IsMainGrid);

        bool IsMainGrid(EntityUid id) => HasComp<BecomesStationComponent>(id) ||
            TryComp<StationMemberComponent>(id, out var member) &&
            TryComp<StationDataComponent>(member.Station, out var data) && _station.GetLargestGrid((member.Station, data)) == id;
    }

    private bool CanAdjustIFF(EntityUid uid, EntityUid user, TransformComponent transform)
    {
        if (!transform.Anchored || transform.GridUid is not { } grid ||
            !this.IsPowered(uid, EntityManager) || !_accessReader.IsAllowed(user, uid))
            return false;

        if (!IsStationIFF(grid))
            return true;

        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg"), uid);
        _popup.PopupEntity(Loc.GetString("iff-console-station-iff-error"), uid, user);
        return false;
    }

    private void OnIFFApplyRadarSettings(EntityUid uid, IFFConsoleComponent component, IFFApplyRadarSettingsMessage args)
    {
        var transform = Transform(uid);
        if (transform.GridUid is not { } grid || !CanAdjustIFF(uid, args.Actor, transform))
            return;

        const int limit = IFFApplyRadarSettingsMessage.MaxCallsignLength;
        var name = args.Name?.Trim();
        var color = args.Color;
        if (name is not { Length: > 0 and <= limit } ||
            name.Any(c => c is '[' or ']' || char.GetUnicodeCategory(c) is
                UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) ||
            color is not { R: >= 0 and <= 1, G: >= 0 and <= 1, B: >= 0 and <= 1 })
        {
            _popup.PopupEntity(Loc.GetString("iff-console-invalid-settings", ("limit", limit)), uid, args.Actor);
            return;
        }

        color.A = 1;
        var labelGrid = ResolveLinkedGridForLabel(grid);
        if (Name(labelGrid) == name && GetIFFColor(grid) == color)
            return;

        // All decks use the lowest deck's callsign but have their own radar colour.
        _metadata.SetEntityName(labelGrid, name);
        foreach (var deck in RadarDecks(grid))
        {
            var iff = EnsureComp<IFFComponent>(deck);
            if (iff.Color == color)
                UpdateIFFInterfaces(deck, iff); // A rename alone also updates open consoles.
            else
                SetIFFColor(deck, color, iff);
        }
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Shuttle/radar_ping.ogg"), uid);
    }
}
