// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DeviceNetwork;
using Content.Shared.TextScreen;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Screens;

/// <summary>
/// Event-driven signal screen handling. No polling or entity scan is required.
/// </summary>
public sealed class SignalScreenSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedDeviceLinkSystem _device = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SignalScreenComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<SignalScreenComponent, SignalReceivedEvent>(OnSignalReceived);
    }

    private void OnInit(Entity<SignalScreenComponent> ent, ref ComponentInit args)
    {
        _device.EnsureSinkPorts(ent.Owner, ent.Comp.TextPort);
    }

    private void OnSignalReceived(Entity<SignalScreenComponent> ent, ref SignalReceivedEvent args)
    {
        TrySetText(ent, args.Port, args.Data);
    }

    public bool TrySetText(
        Entity<SignalScreenComponent> ent,
        ProtoId<SinkPortPrototype> port,
        NetworkPayload? data)
    {
        if (port != ent.Comp.TextPort || data == null)
            return false;

        string text;
        if (data.TryGetValue<string>("logic_string", out var stringValue))
            text = stringValue;
        else if (data.TryGetValue<int>("logic_int", out var intValue))
            text = intValue.ToString();
        else if (data.TryGetValue<SignalState>(DeviceNetworkConstants.LogicState, out var state))
        {
            text = state switch
            {
                SignalState.High => "true",
                SignalState.Low => "false",
                _ => "pulse",
            };
        }
        else
        {
            return false;
        }

        return Display(ent, text);
    }

    private bool Display(Entity<SignalScreenComponent> ent, string text)
    {
        // A circuit sends changes only. Keep the latest value and one timer per screen.
        if (ent.Comp.PendingText != null)
        {
            ent.Comp.PendingText = text;
            return false;
        }

        var now = _timing.CurTime;
        var delay = IsPaused(ent.Owner) ? ent.Comp.ChangeCooldown : ent.Comp.NextChange - now;
        if (delay > TimeSpan.Zero)
        {
            ent.Comp.PendingText = text;
            // A timer scheduled by a timer can run in the same tick. Avoid a zero-delay retry.
            var minimum = _timing.TickPeriod * 2;
            Timer.Spawn(delay < minimum ? minimum : delay, () => Flush(ent));
            return false;
        }

        ent.Comp.NextChange = now + ent.Comp.ChangeCooldown;
        _appearance.SetData(ent.Owner, TextScreenVisuals.ScreenText, text);
        return true;
    }

    private void Flush(Entity<SignalScreenComponent> ent)
    {
        if (ent.Comp.Deleted || ent.Comp.PendingText is not { } text)
            return;

        ent.Comp.PendingText = null;
        Display(ent, text);
    }
}
