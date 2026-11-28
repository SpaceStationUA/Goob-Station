// SPDX-FileCopyrightText: 2017-2026 Space Wizards Federation
// SPDX-FileCopyrightText: 2024-2026 Starlight
// SPDX-License-Identifier: MIT

using Robust.Client.Graphics;

namespace Content.Client._Pirate.Light;

public sealed class HeatHazeSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;

    private HeatHazeOverlay? _overlay;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new HeatHazeOverlay();
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<HeatHazeOverlay>();
        _overlay?.Dispose();
        _overlay = null;
        base.Shutdown();
    }
}
