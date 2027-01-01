// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Shared._Pirate.Poker;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Poker;

[RegisterComponent]
public sealed partial class PokerTableComponent : Component
{
    [DataField] public int BigBlind = 100;
    [DataField] public int SmallBlind = 50;
    [DataField] public int MaxPlayers = 6;
    [DataField] public int MinPlayers = 2;
    [DataField] public int StartingBuyIn = 2000;

    public readonly PokerGame Game = new();
    public uint Revision;
    public TimeSpan Deadline;
}

public sealed class PokerTableSystem : EntitySystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const PokerUiKey Key = PokerUiKey.Key;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PokerTableComponent, EntityTerminatingEvent>(OnTerminating);
        // Detachment normally preserves open UIs. Cash out disconnected seats through OnClosed.
        SubscribeLocalEvent<PlayerDetachedEvent>(ev => _ui.CloseUserUis<PokerUiKey>(ev.Entity));
        Subs.BuiEvents<PokerTableComponent>(Key, subs =>
        {
            subs.Event<BoundUIClosedEvent>(OnClosed);
            subs.Event<PokerActionMessage>(OnAction);
        });
    }

    private void OnAction(Entity<PokerTableComponent> ent, ref PokerActionMessage args)
    {
        var actor = args.Actor;
        if (TerminatingOrDeleted(ent.Owner) || !_ui.IsUiOpen(ent.Owner, Key, actor))
            return;

        if (args.Action == PokerAction.Request)
        {
            SendState(ent, actor);
            return;
        }

        if (args.Revision != ent.Comp.Revision || !_blocker.CanInteract(actor, ent.Owner) ||
            !_interaction.InRangeAndAccessible(actor, ent.Owner))
            return;

        var game = ent.Comp.Game;
        var player = game.Players.Find(p => p.Entity == actor);
        if (args.Action == PokerAction.Join)
        {
            if (player != null || !CanJoin(ent.Comp))
                return;

            if (!TryBuyIn(ent.Comp, actor))
            {
                _popup.PopupEntity(Loc.GetString("poker-not-enough-cash"), ent.Owner, actor);
                return;
            }
        }
        else if (player == null || player.Left)
            return;
        else if (args.Action == PokerAction.Leave)
        {
            Leave(ent, player);
            return;
        }
        else if (args.Action == PokerAction.Start)
        {
            if (!CanStart(ent.Comp))
                return;

            var deck = new List<PokerCard>(52);
            foreach (var suit in Enum.GetValues<CardSuit>())
            foreach (var rank in Enum.GetValues<CardRank>())
                deck.Add(new PokerCard(suit, rank));
            _random.Shuffle(deck);
            game.Start(deck, ent.Comp.SmallBlind, ent.Comp.BigBlind);
        }
        else if (!game.Act(player, args.Action, args.Amount))
            return;

        Refresh(ent);
    }

    private static bool CanJoin(PokerTableComponent table)
        => table.Game.Phase == PokerRoundPhase.Waiting && table.Game.Players.Count < table.MaxPlayers;

    private static bool CanStart(PokerTableComponent table)
        => table.Game.Phase == PokerRoundPhase.Waiting && table.Game.Players.Count >= table.MinPlayers;

    private bool TryBuyIn(PokerTableComponent table, EntityUid actor)
    {
        // Pirate: only accept actual credits held by the player. Never count arbitrary nested items.
        foreach (var item in _hands.EnumerateHeld(actor))
        {
            if (!TryComp<StackComponent>(item, out var stack) || stack.StackTypeId.Id != "Credit" ||
                stack.Unlimited || stack.Count <= 0 || EntityManager.IsQueuedForDeletion(item))
                continue;

            var amount = Math.Min(table.StartingBuyIn, stack.Count);
            if (amount <= 0 || table.Game.Players.Sum(p => (long) p.Stack) + amount > int.MaxValue / 2 ||
                !_stacks.TryUse((item, stack), amount))
                return false;

            table.Game.Players.Add(new PokerPlayer(actor, Identity.Name(actor, EntityManager), amount));
            return true;
        }
        return false;
    }

    private void OnClosed(Entity<PokerTableComponent> ent, ref BoundUIClosedEvent args)
    {
        var actor = args.Actor;
        if (!TerminatingOrDeleted(ent.Owner) &&
            ent.Comp.Game.Players.Find(p => p.Entity == actor && !p.Left) is { } player)
            Leave(ent, player);
    }

    private void Leave(Entity<PokerTableComponent> ent, PokerPlayer player)
    {
        var game = ent.Comp.Game;
        var previous = game.Current;
        game.Leave(player);
        CashOut(ent.Owner, player);
        Refresh(ent, previous != game.Current);
    }

    private void CashOut(EntityUid table, PokerPlayer player)
    {
        var amount = player.Stack;
        if (amount <= 0)
            return;

        player.Stack = 0;
        var present = !TerminatingOrDeleted(player.Entity);
        var cash = SpawnNextToOrDrop("SpaceCash", present ? player.Entity : table);
        _stacks.SetCount((cash, null), amount);
        if (present)
            _hands.TryPickupAnyHand(player.Entity, cash);
    }

    private void OnTerminating(Entity<PokerTableComponent> ent, ref EntityTerminatingEvent args)
    {
        foreach (var player in ent.Comp.Game.Players)
        {
            player.Stack += player.Committed;
            player.Committed = 0;
            CashOut(ent.Owner, player);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<PokerTableComponent>();
        while (query.MoveNext(out var uid, out var table))
        {
            var game = table.Game;
            if (game.Phase == PokerRoundPhase.Waiting || _timing.CurTime < table.Deadline)
                continue;

            if (game.Phase == PokerRoundPhase.Showdown)
                game.Reset();
            else if (game.Current is { } player)
                game.Act(player, player.CurrentBet == game.CurrentBet ? PokerAction.Check : PokerAction.Fold);
            Refresh((uid, table));
        }
    }

    private void Refresh(Entity<PokerTableComponent> ent, bool resetTimer = true)
    {
        var game = ent.Comp.Game;
        ent.Comp.Revision++;
        if (resetTimer)
            ent.Comp.Deadline = _timing.CurTime + TimeSpan.FromSeconds(game.Current == null ? 5 : 45);

        if (game.Phase == PokerRoundPhase.Showdown)
        {
            foreach (var player in game.Players.Where(p => p.Left))
                CashOut(ent.Owner, player);
        }

        foreach (var viewer in _ui.GetActors(ent.Owner, Key))
            SendState(ent, viewer);
    }

    private void SendState(Entity<PokerTableComponent> ent, EntityUid viewer)
    {
        var table = ent.Comp;
        var game = table.Game;
        var mine = game.Players.FindIndex(p => p.Entity == viewer && !p.Left);
        var message = new PokerTableMessage
        {
            Revision = table.Revision,
            MySeatIndex = mine,
            Phase = game.Phase,
            CommunityCards = game.Board.ToArray(),
            Pot = game.Phase == PokerRoundPhase.Showdown ? game.Players.Sum(p => p.Payout) : game.Pot,
            CurrentBet = game.CurrentBet,
            MinRaise = game.MinRaise,
            BuyIn = table.StartingBuyIn,
            BigBlind = table.BigBlind,
            SmallBlind = table.SmallBlind,
            CanJoin = mine == -1 && CanJoin(table),
            CanStart = mine >= 0 && CanStart(table),
            CanRaise = mine >= 0 && game.CanRaise(game.Players[mine]),
            Players = game.Players.Select((p, index) => new PokerPlayerState
            {
                PlayerName = p.Name,
                Stack = p.Stack,
                CurrentBet = p.CurrentBet,
                Payout = p.Payout,
                Status = p.Status,
                Hand = p.Hand,
                HoleCards = index == mine || p.Hand != null ? p.Cards : null,
                IsCurrentTurn = p == game.Current,
                IsDealer = index == game.Dealer && game.Phase != PokerRoundPhase.Waiting,
            }).ToArray(),
        };
        _ui.ServerSendUiMessage(ent.Owner, Key, message, viewer);
    }
}
