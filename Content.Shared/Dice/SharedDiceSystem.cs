// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Dice; // Pirate
using Robust.Shared.Network;
using Robust.Shared.Random;
using Content.Shared.Examine;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared.Dice;

public abstract class SharedDiceSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!; // Pirate
    [Dependency] private IRobustRandom _random = default!; // Pirate
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DiceComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<DiceComponent, LandEvent>(OnLand);
        SubscribeLocalEvent<DiceComponent, ExaminedEvent>(OnExamined);
    }

    private void OnUseInHand(Entity<DiceComponent> entity, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        Roll(entity, args.User);
        args.Handled = true;
    }

    private void OnLand(Entity<DiceComponent> entity, ref LandEvent args)
    {
        Roll(entity, thrower: args.User); // Pirate: retain thrower for dice of fate.
    }

    private void OnExamined(Entity<DiceComponent> entity, ref ExaminedEvent args)
    {
        //No details check, since the sprite updates to show the side.
        using (args.PushGroup(nameof(DiceComponent)))
        {
            args.PushMarkup(Loc.GetString("dice-component-on-examine-message-part-1", ("sidesAmount", entity.Comp.Sides)));
            args.PushMarkup(Loc.GetString("dice-component-on-examine-message-part-2",
                ("currentSide", entity.Comp.CurrentValue)));
        }
    }

    private void SetCurrentSide(Entity<DiceComponent> entity, int side)
    {
        if (side < 1 || side > entity.Comp.Sides)
        {
            Log.Error($"Attempted to set die {ToPrettyString(entity)} to an invalid side ({side}).");
            return;
        }

        entity.Comp.CurrentValue = (side - entity.Comp.Offset) * entity.Comp.Multiplier;
        Dirty(entity);
    }

    public void SetCurrentValue(Entity<DiceComponent> entity, int value)
    {
        if (value % entity.Comp.Multiplier != 0 || value / entity.Comp.Multiplier + entity.Comp.Offset < 1)
        {
            Log.Error($"Attempted to set die {ToPrettyString(entity)} to an invalid value ({value}).");
            return;
        }

        SetCurrentSide(entity, value / entity.Comp.Multiplier + entity.Comp.Offset);
    }

    private void Roll(Entity<DiceComponent> entity, EntityUid? user = null, EntityUid? thrower = null)
    {
        // Pirate: fate has permanent consequences. Only the server rolls it.
        var fate = TryComp<DiceOfFateComponent>(entity, out var die);
        if (fate && (_net.IsClient || die!.Used))
            return;

        var roll = fate
            ? _random.Next(1, entity.Comp.Sides + 1)
            : new System.Random((int) _timing.CurTick.Value).Next(1, entity.Comp.Sides + 1);
        SetCurrentSide(entity, roll);

        var popupString = Loc.GetString("dice-component-on-roll-land",
            ("die", entity),
            ("currentSide", entity.Comp.CurrentValue));
        if (fate)
        {
            _popup.PopupEntity(popupString, entity);
            _audio.PlayPvs(entity.Comp.Sound, entity.Owner);
        }
        else
        {
            _popup.PopupPredicted(popupString, entity, user);
            _audio.PlayPredicted(entity.Comp.Sound, entity, user);
        }

        // A fate effect may immediately destroy the die or its holder.
        var rolled = new DiceRolledEvent { User = user ?? thrower };
        RaiseLocalEvent(entity, ref rolled);
    }
}
