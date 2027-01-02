// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Lavaland.Legion;
using Robust.Client.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Client._Lavaland.Legion;

public sealed class LegionHallucinationSystem : EntitySystem
{
    [Dependency] private readonly ISharedPlayerManager _player = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly AppearanceSystem _appearance = default!;

    private const string LayerKey = "legion-hallucination";
    private const float UpdateInterval = 0.1f;

    private static readonly SpriteSpecifier LegionSprite =
        new SpriteSpecifier.Rsi(new ResPath("_Lavaland/Mobs/legion.rsi"), "legion");

    private readonly Dictionary<EntityUid, HashSet<object>> _hidden = new();

    private float _accumulator;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LegionCorruptedComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < UpdateInterval)
            return;

        _accumulator = 0f;
        Refresh();
    }

    private void OnShutdown(Entity<LegionCorruptedComponent> ent, ref ComponentShutdown args)
    {
        if (_player.LocalEntity == ent.Owner)
            ClearAll();
    }

    private void Refresh()
    {
        if (_player.LocalEntity is not { Valid: true } local ||
            !TryComp<LegionCorruptedComponent>(local, out var corrupted))
        {
            ClearAll();
            return;
        }

        var active = new HashSet<EntityUid>();

        if (corrupted.Mode is LegionHallucinationMode.Self or LegionHallucinationMode.Both &&
            TryComp<SpriteComponent>(local, out var selfSprite))
        {
            active.Add(local);
            Apply(local, selfSprite);
        }

        if (corrupted.Mode is LegionHallucinationMode.Random or LegionHallucinationMode.Both)
        {
            foreach (var other in corrupted.Replaced)
            {
                if (other == local || TerminatingOrDeleted(other) ||
                    !TryComp<SpriteComponent>(other, out var otherSprite))
                    continue;

                active.Add(other);
                Apply(other, otherSprite);
            }
        }

        foreach (var uid in _hidden.Keys.ToArray())
        {
            if (!active.Contains(uid))
                Restore(uid);
        }
    }

    private void Apply(EntityUid uid, SpriteComponent sprite)
    {
        if (!_hidden.TryGetValue(uid, out var hidden))
        {
            hidden = new HashSet<object>();
            _hidden[uid] = hidden;
        }

        var hasMine = _sprite.LayerMapTryGet((uid, sprite), LayerKey, out var mine, false);
        var count = sprite.AllLayers.Count();
        for (var i = 0; i < count; i++)
        {
            if (hasMine && i == mine)
                continue;

            var layer = sprite[i];
            if (!layer.Visible)
                continue;

            hidden.Add(layer);
            _sprite.LayerSetVisible((uid, sprite), i, false);
        }

        if (!hasMine)
            _sprite.LayerMapReserve((uid, sprite), LayerKey);

        _sprite.LayerSetSprite((uid, sprite), LayerKey, LegionSprite);
        _sprite.LayerSetVisible((uid, sprite), LayerKey, true);
    }

    private void Restore(EntityUid uid)
    {
        if (!_hidden.Remove(uid, out var hidden))
            return;

        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        if (sprite.LayerMapTryGet(LayerKey, out _))
            sprite.RemoveLayer(LayerKey);

        var count = sprite.AllLayers.Count();
        for (var i = 0; i < count; i++)
        {
            if (hidden.Contains(sprite[i]))
                _sprite.LayerSetVisible((uid, sprite), i, true);
        }

        if (TryComp<AppearanceComponent>(uid, out var appearance))
            _appearance.QueueUpdate(uid, appearance);
    }

    private void ClearAll()
    {
        foreach (var uid in _hidden.Keys.ToArray())
        {
            Restore(uid);
        }
    }
}
