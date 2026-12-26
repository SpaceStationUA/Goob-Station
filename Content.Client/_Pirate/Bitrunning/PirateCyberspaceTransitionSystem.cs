using Content.Shared._DV.CCVars;
using Content.Shared._Pirate.Bitrunning;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Bitrunning;

/// <summary>
/// Drives the full-screen cyberspace transition overlay while the local player has
/// <see cref="PirateCyberspaceTransitionComponent"/>.
/// </summary>
public sealed class PirateCyberspaceTransitionSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IOverlayManager _overlayManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private PirateCyberspaceOverlay _overlay = default!;
    private bool _active;
    private TimeSpan _start;
    private TimeSpan _duration;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new PirateCyberspaceOverlay();

        SubscribeLocalEvent<PirateCyberspaceTransitionComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PirateCyberspaceTransitionComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PirateCyberspaceTransitionComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<PirateCyberspaceTransitionComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    private void OnStartup(Entity<PirateCyberspaceTransitionComponent> ent, ref ComponentStartup args)
    {
        if (_player.LocalEntity == ent.Owner)
            Begin(ent.Comp);
    }

    private void OnAttached(Entity<PirateCyberspaceTransitionComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        Begin(ent.Comp);
    }

    private void OnShutdown(Entity<PirateCyberspaceTransitionComponent> ent, ref ComponentShutdown args)
    {
        if (_player.LocalEntity == ent.Owner)
            Stop();
    }

    private void OnDetached(Entity<PirateCyberspaceTransitionComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        Stop();
    }

    private void Begin(PirateCyberspaceTransitionComponent comp)
    {
        if (comp.Duration <= TimeSpan.Zero || _cfg.GetCVar(DCCVars.NoVisionFilters))
            return;

        _duration = comp.Duration;
        _start = _timing.RealTime;
        _overlay.Returning = comp.Returning;
        _overlay.Progress = 0f;

        if (_active)
            return;

        _active = true;
        _overlayManager.AddOverlay(_overlay);
    }

    private void Stop()
    {
        if (!_active)
            return;

        _active = false;
        _overlayManager.RemoveOverlay(_overlay);
    }

    public override void Shutdown()
    {
        Stop();
        _overlay.Dispose();
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_active)
            return;

        var progress = (float) ((_timing.RealTime - _start) / _duration);
        if (progress >= 1f)
        {
            Stop();
            return;
        }

        _overlay.Progress = progress;
    }
}
