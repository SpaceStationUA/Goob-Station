using Content.Client.Items;
using Content.Client.Message;
using Content.Shared._Pirate.RCD.Components;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.RCD;

public sealed class RPDSystem : EntitySystem
{
    private RCDSystem _rcdSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        _rcdSystem = EntityManager.System<RCDSystem>();
        Subs.ItemStatus<RCDComponent>(OnItemStatus);
    }

    private Control? OnItemStatus(Entity<RCDComponent> entity)
    {
        return HasComp<RCDModeSwitchComponent>(entity) || entity.Comp.IsRpd || entity.Comp.IsRPLD
            ? new RPDModeStatusControl(entity, _rcdSystem, EntityManager)
            : null;
    }

    private sealed class RPDModeStatusControl : Control
    {
        private readonly RichTextLabel _label = new()
        {
            StyleClasses = { "ItemStatus" },
        };

        private readonly EntityUid _uid;
        private readonly RCDSystem _rcdSystem;
        private readonly IEntityManager _entManager;

        public RPDModeStatusControl(Entity<RCDComponent> entity, RCDSystem rcdSystem, IEntityManager entManager)
        {
            _uid = entity.Owner;
            _rcdSystem = rcdSystem;
            _entManager = entManager;
            AddChild(_label);
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);

            if (!_entManager.TryGetComponent<RCDComponent>(_uid, out var rcd) || (!rcd.IsRpd && !rcd.IsRPLD))
            {
                _label.Visible = false;
                return;
            }

            _label.Visible = true;

            var currentMode = _rcdSystem.GetCurrentRpdMode(_uid);
            var modeKey = $"rcd-rpd-mode-{currentMode.ToString().ToLowerInvariant()}";
            var modeName = Robust.Shared.Localization.Loc.GetString(modeKey);

            _label.SetMarkup(Robust.Shared.Localization.Loc.GetString("rcd-item-status-mode",
                ("mode", $"[color=cyan]{modeName}[/color]")));
        }
    }
}
