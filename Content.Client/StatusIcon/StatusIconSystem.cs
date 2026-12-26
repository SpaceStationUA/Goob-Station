// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.StatusIcon.Components;
using Content.Shared.CCVar;
using Content.Shared.Ghost;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.Whitelist;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;

namespace Content.Client.StatusIcon;

/// <summary>
/// This handles rendering gathering and rendering icons on entities.
/// </summary>
public sealed class StatusIconSystem : SharedStatusIconSystem
{
    [Dependency] private readonly IConfigurationManager _configuration = default!;
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly EntityWhitelistSystem _entityWhitelist = default!;

    private bool _globalEnabled;
    private bool _localEnabled;
    private EntityQuery<StealthComponent> _stealthQuery;
    private EntityQuery<SpriteComponent> _spriteQuery;
    private EntityQuery<GhostComponent> _ghostQuery;
    private EntityQuery<ForceHideIconsComponent> _forceHideQuery;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        _stealthQuery = GetEntityQuery<StealthComponent>();
        _spriteQuery = GetEntityQuery<SpriteComponent>();
        _ghostQuery = GetEntityQuery<GhostComponent>();
        _forceHideQuery = GetEntityQuery<ForceHideIconsComponent>();
        Subs.CVar(_configuration, CCVars.LocalStatusIconsEnabled, OnLocalStatusIconChanged, true);
        Subs.CVar(_configuration, CCVars.GlobalStatusIconsEnabled, OnGlobalStatusIconChanged, true);
    }

    private void OnLocalStatusIconChanged(bool obj)
    {
        _localEnabled = obj;
        UpdateOverlayVisible();
    }

    private void OnGlobalStatusIconChanged(bool obj)
    {
        _globalEnabled = obj;
        UpdateOverlayVisible();
    }

    private void UpdateOverlayVisible()
    {
        if (_overlay.RemoveOverlay<StatusIconOverlay>())
            return;

        if (_globalEnabled && _localEnabled)
            _overlay.AddOverlay(new StatusIconOverlay());
    }

    public List<StatusIconData> GetStatusIcons(EntityUid uid, MetaDataComponent? meta = null)
    {
        var list = new List<StatusIconData>();
        GetStatusIcons(uid, list, meta);
        return list;
    }

    public void GetStatusIcons(EntityUid uid, List<StatusIconData> target, MetaDataComponent? meta = null)
    {
        target.Clear();
        if (!Resolve(uid, ref meta))
            return;

        if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        if (uid != _playerManager.LocalEntity && _forceHideQuery.HasComp(uid))
            return;

        var ev = new GetStatusIconsEvent(uid, target); // Goob edit
        RaiseLocalEvent(uid, ref ev, true); // Goob - broadcast
    }

    /// <summary>
    /// For overlay to check if an entity can be seen.
    /// </summary>
    public bool IsVisible(Entity<MetaDataComponent> ent, StatusIconData data)
    {
        var viewer = _playerManager.LocalSession?.AttachedEntity;
        return IsVisible(ent, data, viewer, _ghostQuery.HasComp(viewer));
    }

    public bool IsVisible(Entity<MetaDataComponent> ent, StatusIconData data, EntityUid? viewer, bool viewerIsGhost)
    {
        if (data.VisibleToOwner && viewer == ent.Owner) // WD EDIT: not always show our icons to our entity
            return true;

        if (data.HideInContainer && (ent.Comp.Flags & MetaDataFlags.InContainer) != 0)
            return false;

        if (data.HideOnStealth && _stealthQuery.TryComp(ent.Owner, out var stealth) && stealth.Enabled)
            return false;

        if (_spriteQuery.TryComp(ent.Owner, out var sprite) && !sprite.Visible)
            return false;

        if (data.ShowTo != null && !_entityWhitelist.IsValid(data.ShowTo, viewer))
            return false;

        // Pirate: apply the viewer whitelist before allowing ghost visibility.
        if (viewerIsGhost)
            return data.VisibleToGhosts;

        return true;
    }
}
