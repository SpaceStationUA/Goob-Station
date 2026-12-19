using Content.Client.Items;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Psionics.Glimmer;

namespace Content.Client.Psionics.Glimmer;

/// <summary>
/// Shows the disturbance detector reading next to the item in hand.
/// </summary>
public sealed class DisturbanceDetectorSystem : EntitySystem
{
    [Dependency] private readonly ItemToggleSystem _toggle = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.ItemStatus<DisturbanceDetectorComponent>(ent => new DisturbanceDetectorStatusControl(ent, _toggle));
    }
}
