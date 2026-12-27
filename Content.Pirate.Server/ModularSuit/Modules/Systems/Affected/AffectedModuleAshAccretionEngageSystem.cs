// Adapted from wega-team/ss14-wega #600.
using Content.Pirate.Shared.ModularSuit;
using Content.Shared._Lavaland.Procedural.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class AffectedModuleAshAccretionEngageSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<AffectedModuleAshAccretionComponent, ModularSuitComponent>();
        while (query.MoveNext(out var uid, out var coating, out var suit))
        {
            var engaged = suit.Active && suit.Wearer is { } user
                && TryComp<TransformComponent>(user, out var transform)
                && HasComp<LavalandMapComponent>(transform.MapUid);
            if (coating.Engaged == engaged)
                continue;

            coating.Engaged = engaged;
            Dirty(uid, coating);

            if (suit.Wearer is not { } wearer || TerminatingOrDeleted(wearer))
                continue;

            _speed.RefreshMovementSpeedModifiers(wearer);
            _popup.PopupEntity(Loc.GetString(engaged
                ? "modsuit-ash-accretion-engaged"
                : "modsuit-ash-accretion-disengaged"), wearer, wearer);
        }
    }
}
