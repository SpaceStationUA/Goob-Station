// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.EUI;
using Content.Shared._Pirate.CrewChoice;
using Content.Shared.Eui;
using Content.Shared.GameTicking;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.CrewChoice;

/// <summary>Each EUI belongs to one session and one body. Closing it means opting out.</summary>
public sealed class CrewChoiceSystem : EntitySystem
{
    [Dependency] private readonly EuiManager _eui = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    private readonly Dictionary<EntityUid, CrewChoiceEui> _pending = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerDetachedEvent>(ev => _pending.GetValueOrDefault(ev.Entity)?.Close());
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            foreach (var ui in _pending.Values.ToArray())
                ui.Close();
        });
    }

    public bool Offer(EntityUid body, string title, string description, string[] choices, TimeSpan duration,
        Action<int> accept)
    {
        if (!TryComp<ActorComponent>(body, out var actor) || _pending.ContainsKey(body) || choices.Length == 0)
            return false;

        var state = new CrewChoiceState(title, description, choices, _timing.CurTime + duration);
        var ui = new CrewChoiceEui(this, body, state, accept);
        _pending.Add(body, ui);
        _eui.OpenEui(ui, actor.PlayerSession);
        Timer.Spawn(duration, () =>
        {
            if (_pending.GetValueOrDefault(body) == ui)
                ui.Close();
        });
        return true;
    }

    internal CrewChoiceEui? GetOffer(EntityUid body) => _pending.GetValueOrDefault(body);

    internal void Select(CrewChoiceEui ui, int index)
    {
        if (_pending.GetValueOrDefault(ui.Body) != ui || ui.Player.AttachedEntity != ui.Body ||
            _timing.CurTime >= ui.State.Deadline || index < 0 || index >= ui.State.Choices.Length)
            return;

        ui.Close();
        ui.Accept(index);
    }

    internal void Closed(EntityUid body) => _pending.Remove(body);
}

internal sealed class CrewChoiceEui(CrewChoiceSystem system, EntityUid body, CrewChoiceState state, Action<int> accept)
    : BaseEui
{
    internal readonly EntityUid Body = body;
    internal readonly CrewChoiceState State = state;
    internal readonly Action<int> Accept = accept;

    public override void Opened() => StateDirty();
    public override EuiStateBase GetNewState() => State;
    public override void Closed() => system.Closed(Body);

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (msg is SelectCrewChoice choice)
            system.Select(this, choice.Index);
        else
            base.HandleMessage(msg);
    }
}
