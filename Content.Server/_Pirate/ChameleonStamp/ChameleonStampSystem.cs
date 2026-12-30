using Robust.Shared.Utility;
using Content.Shared._Pirate.ChameleonStamp;
using Content.Shared.Paper;

namespace Content.Server._Pirate.ChameleonStamp;

public sealed partial class ChameleonStampSystem : SharedChameleonStampSystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ChameleonStampComponent, ChameleonStampApplySettingsMessage>(OnApplySettings);

        UpdatePresets();
    }

    private void OnApplySettings(Entity<ChameleonStampComponent> entity, ref ChameleonStampApplySettingsMessage args)
    {
        if (!TryComp<StampComponent>(entity, out var stamp))
            return;

        if (args.CustomName is { Length: > 80 } || args.CustomDescription is { Length: > 512 }
            || args.StampedName is { Length: > 80 }
            || !float.IsFinite(args.CustomStampColor.R) || !float.IsFinite(args.CustomStampColor.G)
            || !float.IsFinite(args.CustomStampColor.B) || !float.IsFinite(args.CustomStampColor.A))
            return;

        if (args.CustomStampColor.R is < 0 or > 1 || args.CustomStampColor.G is < 0 or > 1
            || args.CustomStampColor.B is < 0 or > 1 || args.CustomStampColor.A is < 0 or > 1)
            return;

        if (!ValidatePreset(args.SelectedStampColorPrototype, out _, out _))
            return;

        if (!ValidatePreset(args.SelectedStampStatePrototype, out var stampStatePrototype, out var stampStateComponent))
            return;

        if (!ValidatePreset(args.SelectedStampSpritePrototype, out var stampSpritePrototype, out var stampSpriteComponent))
            return;

        // Color
        entity.Comp.SelectedStampColorPrototype = args.SelectedStampColorPrototype;
        entity.Comp.CustomStampColor = args.CustomStampColor;
        stamp.StampedColor = args.CustomStampColor;

        // StampedName
        entity.Comp.StampedName = args.StampedName == null ? null : FormattedMessage.RemoveMarkupPermissive(args.StampedName);
        stamp.StampedName = entity.Comp.StampedName ?? stampSpriteComponent.StampedName;

        // Metadata
        if (args.CustomName == null)
            ApplyName(entity, stampSpritePrototype.Name);
        else
            ApplyName(entity, FormattedMessage.RemoveMarkupPermissive(args.CustomName), true);

        if (args.CustomDescription == null)
            ApplyDescription(entity, stampSpritePrototype.Description);
        else
            ApplyDescription(entity, FormattedMessage.RemoveMarkupPermissive(args.CustomDescription), true);

        // StampState
        entity.Comp.SelectedStampStatePrototype = args.SelectedStampStatePrototype;
        stamp.StampState = stampStateComponent.StampState;
        stamp.StampLargeIcon = stampStateComponent.StampLargeIcon;

        // StampSprite
        entity.Comp.SelectedStampSpritePrototype = args.SelectedStampSpritePrototype;

        Dirty(entity);
        Dirty(entity, stamp);

        void ApplyDescription(Entity<ChameleonStampComponent> entity, string value, bool applyToComponent = false)
        {
            _metaData.SetEntityDescription(entity, value);
            entity.Comp.CustomDescription = applyToComponent ? value : null;
        }

        void ApplyName(Entity<ChameleonStampComponent> entity, string value, bool applyToComponent = false)
        {
            _metaData.SetEntityName(entity, value);
            entity.Comp.CustomName = applyToComponent ? value : null;
        }
    }
}
