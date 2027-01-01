// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Rinary1, #7701)
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.CCVars;
using Robust.Client;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Graphics;

public sealed partial class GraphicsQualityManager
{
    [Dependency] private IBaseClient _client = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ILogManager _log = default!;
    [Dependency] private IPlayerManager _player = default!;

    /// <summary>
    /// Time after joining the game or changing the preset before frames are measured, so loading hitches are skipped.
    /// </summary>
    private static readonly TimeSpan _warmupTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _settleTime = TimeSpan.FromSeconds(5);

    private const float MeasureWindowSeconds = 8f;

    private const float MaxFrameSeconds = 1f;

    private ISawmill _sawmill = default!;

    /// <summary>
    /// Raised once the preset, the automatic flag or the options a preset sets have all been changed.
    /// </summary>
    public event Action? Changed;

    private bool _applying;
    private bool _dirty;

    private EntityUid? _lastEntity;
    private TimeSpan _measureFrom;
    private float _windowTime;
    private int _windowFrames;
    private readonly AdaptiveQuality _adaptive = new();

    public GraphicsQualityLevel Level
    {
        get
        {
            var level = (GraphicsQualityLevel) _cfg.GetCVar(PirateVars.GraphicsQuality);
            return Enum.IsDefined(level) ? level : GraphicsQualityLevel.Custom;
        }
    }

    public bool Auto => _cfg.GetCVar(PirateVars.GraphicsQualityAuto);

    public void Initialize()
    {
        _sawmill = _log.GetSawmill("graphics.quality");

        // Pirate: migrate only the new options. Otherwise old Low/Medium profiles become
        // Custom on launch and silently turn on expensive rendering passes.
        if (!_cfg.GetCVar(PirateVars.RenderingPresetInitialized))
        {
            var level = Level;
            if (level != GraphicsQualityLevel.Custom)
            {
                foreach (var entry in GraphicsQualityPresets.RenderingEntries)
                    entry.Apply(_cfg, level, saveCustom: false);
            }

            _cfg.SetCVar(PirateVars.RenderingPresetInitialized, true);
        }

        foreach (var entry in GraphicsQualityPresets.Entries)
        {
            entry.Subscribe(_cfg, OnPresetOptionChanged);
        }

        _cfg.OnValueChanged(CVars.DisplayVSync, _ => ResetSamples());
        _cfg.OnValueChanged(CVars.DisplayMaxFPS, _ =>
        {
            if (!_cfg.GetCVar(CVars.DisplayVSync))
                ResetSamples();
        });
        _cfg.OnValueChanged(PirateVars.GraphicsQualityAutoMinFps, _ => ResetSamples());

        // Pirate keeps existing graphics settings until the player explicitly selects a preset.
        _dirty = true;
    }

    /// <summary>
    /// Sets a fixed preset and turns the automatic adjustment off.
    /// </summary>
    public void SetLevel(GraphicsQualityLevel level)
    {
        _cfg.SetCVar(PirateVars.GraphicsQualityAuto, false);
        ApplyLevel(level);
    }

    /// <summary>
    /// Turns the automatic preset on and picks the starting preset again.
    /// </summary>
    public void EnableAuto()
    {
        _cfg.SetCVar(PirateVars.GraphicsQualityAuto, true);
        _adaptive.Reset();
        ApplyLevel(GuessLevel());
    }

    public void FrameUpdate(FrameEventArgs args)
    {
        if (_dirty)
        {
            _dirty = false;
            CheckCustom();
        }

        UpdateAdaptive(args.DeltaSeconds);
    }

    /// <summary>
    /// Keep a chosen preset. Starting at High from the default Custom profile avoids
    /// quadrupling the lighting buffer on machines with more than two logical processors.
    /// </summary>
    public GraphicsQualityLevel GuessLevel()
    {
        var cores = Environment.ProcessorCount;
        var level = GraphicsQualityPresets.AutoStart(_cfg, Level, cores);

        _sawmill.Info($"Starting at {level} with {cores} cores.");
        return level;
    }

    private void ApplyLevel(GraphicsQualityLevel level)
    {
        _applying = true;
        try
        {
            GraphicsQualityPresets.Apply(_cfg, level);
        }
        finally
        {
            _applying = false;
        }

        _cfg.SaveToFile();
        RestartMeasuring(_warmupTime);
        Changed?.Invoke();
    }

    private void OnPresetOptionChanged()
    {
        // Checked on the next frame: the options menu saves several options in a row, the preset included.
        if (!_applying)
            _dirty = true;
    }

    private void CheckCustom()
    {
        var level = Level;
        if (level == GraphicsQualityLevel.Custom || GraphicsQualityPresets.Matches(_cfg, level))
            return;

        _sawmill.Info($"An option of the {level} preset was changed by hand, switching to a custom preset.");
        UseCurrentSettings();
    }

    public void UseCurrentSettings()
    {
        GraphicsQualityPresets.UseCurrentSettings(_cfg);
        _cfg.SaveToFile();
        Changed?.Invoke();
    }

    private void UpdateAdaptive(float frameTime)
    {
        // Pause while the player is editing settings, to avoid discarding unsaved changes.
        if (!Auto || Changed != null || _client.RunLevel != ClientRunLevel.InGame)
            return;

        var entity = _player.LocalEntity;
        if (entity != _lastEntity)
        {
            _lastEntity = entity;
            _adaptive.Reset();
            RestartMeasuring(_warmupTime);
        }

        // Unfocused or minimized windows can be throttled by the OS, so their frame rate says nothing.
        if (_adaptive.Stopped || entity == null || !_clyde.IsFocused)
        {
            ResetWindow();
            return;
        }

        if (_timing.RealTime < _measureFrom || frameTime > MaxFrameSeconds)
            return;

        _windowTime += frameTime;
        _windowFrames++;

        if (_windowTime < MeasureWindowSeconds)
            return;

        var fps = _windowFrames / _windowTime;
        ResetWindow();
        var level = Level;
        var target = AdaptiveQuality.TargetFps(
            _cfg.GetCVar(PirateVars.GraphicsQualityAutoMinFps),
            _cfg.GetCVar(CVars.DisplayVSync),
            _cfg.GetCVar(CVars.DisplayMaxFPS));
        var next = _adaptive.Measure(level, fps, target);
        if (level == next)
            return;

        _sawmill.Info($"Averaging {fps:0} FPS, changing graphics from {level} to {next}.");
        ApplyLevel(next);
        if (next < level)
            RestartMeasuring(_settleTime);
    }

    private void ResetSamples()
    {
        // Never compare measurements taken with different frame limits. Keep any warmup in progress.
        _adaptive.Reset();
        ResetWindow();
    }

    private void RestartMeasuring(TimeSpan delay)
    {
        _measureFrom = _timing.RealTime + delay;
        ResetWindow();
    }

    private void ResetWindow()
    {
        _windowTime = 0f;
        _windowFrames = 0;
    }
}
