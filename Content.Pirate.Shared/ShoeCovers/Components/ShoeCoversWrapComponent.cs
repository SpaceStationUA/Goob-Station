using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.ShoeCovers.Components;

[RegisterComponent]
public sealed partial class ShoeCoversWrapComponent : Component
{
    [DataField]
    public TimeSpan WrapDelay = TimeSpan.FromSeconds(1);

    [DataField]
    public SoundSpecifier? WrapSound;

    [DataField]
    public EntityWhitelist? Blacklist;

    [DataField(required: true)]
    public ComponentRegistry AddedComponents = new();
}
