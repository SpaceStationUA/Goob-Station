// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2432 (Natch and fish).

using System.Numerics;
using Content.Client.Resources;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Input;

public abstract class ArrowSequenceOverlay : Overlay
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] protected readonly IEntityManager Entities = default!;
    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] protected readonly IPlayerManager Player = default!;
    [Dependency] protected readonly IResourceCache Resources = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private const string LargeSheet = "/Textures/_Pirate/Interface/ArmWrestling/keys.png";
    private const int SheetColumns = 4;
    private const float ScreenScale = 2f;
    private const float ShakePixels = 3f;
    private const float ShakeRate = 40f;

    private static readonly TimeSpan FumbleFlash = TimeSpan.FromSeconds(0.35);

    protected readonly KeySheet Large;
    private readonly Dictionary<EntityUid, (int Fumbles, TimeSpan? Time)> _fumbles = [];

    protected ArrowSequenceOverlay()
    {
        IoCManager.InjectDependencies(this);
        Large = new KeySheet(Resources.GetTexture(LargeSheet), 24, 27, 2);
    }

    protected float UIScale
    {
        get
        {
            var scale = _config.GetCVar(CVars.DisplayUIScale);
            return scale == 0f ? _ui.DefaultUIScale : scale;
        }
    }

    protected static float ScreenUnit(float scale) => MathF.Max(1f, MathF.Round(ScreenScale * scale));

    protected float Shake(float fumble, float unit)
    {
        return fumble < 1f && !_config.GetCVar(CCVars.ReducedMotion)
            ? MathF.Sin(fumble * ShakeRate) * (1f - fumble) * ShakePixels * unit
            : 0f;
    }

    public void Forget(EntityUid uid)
    {
        _fumbles.Remove(uid);
    }

    protected float FumbleAge(EntityUid uid, int fumbles)
    {
        var now = Timing.RealTime;
        var known = _fumbles.TryGetValue(uid, out var seen);
        if (!known || seen.Fumbles != fumbles)
        {
            seen = (fumbles, known && fumbles > seen.Fumbles ? now : null);
            _fumbles[uid] = seen;
        }

        if (seen.Time is not { } time)
            return 1f;

        return Math.Min(1f, (float) ((now - time) / FumbleFlash));
    }

    protected static void DrawRow(in OverlayDrawArgs args,
        KeySheet keys,
        Vector2 corner,
        float unit,
        Direction[] sequence,
        int progress,
        bool fumbling)
    {
        var caps = SheetColumns * keys.Width;
        Blit(args, keys, corner, unit, caps, 0, keys.Cap);
        var step = new Vector2(keys.Width * unit, 0f);
        var first = corner + new Vector2(keys.Cap * unit, 0f);
        for (var index = 0; index < sequence.Length; index++)
        {
            var state = KeyState.Pending;
            if (fumbling)
                state = KeyState.Fumbled;
            else if (index < progress)
                state = KeyState.Entered;
            else if (index == progress)
                state = KeyState.Next;

            Blit(args, keys, first + step * index, unit, Column(sequence[index]) * keys.Width, (int) state, keys.Width);
        }

        Blit(args, keys, first + step * sequence.Length, unit, caps + keys.Cap, 0, keys.Cap);
    }

    private static void Blit(in OverlayDrawArgs args,
        KeySheet keys,
        Vector2 corner,
        float unit,
        int left,
        int row,
        int width)
    {
        var region = UIBox2.FromDimensions(left, row * keys.Height, width, keys.Height);
        var size = region.Size * unit;
        if (args.Space == OverlaySpace.ScreenSpace)
        {
            args.ScreenHandle.DrawTextureRectRegion(keys.Texture, UIBox2.FromDimensions(corner, size), region);
            return;
        }

        var quad = Box2.FromDimensions(corner - new Vector2(0f, size.Y), size);
        args.WorldHandle.DrawTextureRectRegion(keys.Texture, quad, subRegion: region);
    }

    private static int Column(Direction direction)
    {
        return direction switch
        {
            Direction.South => 1,
            Direction.West => 2,
            Direction.East => 3,
            _ => 0,
        };
    }

    protected readonly record struct KeySheet(Texture Texture, int Width, int Height, int Cap)
    {
        public Vector2 Size(int length, float unit) => new Vector2(length * Width + Cap * 2, Height) * unit;
    }

    private enum KeyState : byte
    {
        Pending,
        Next,
        Entered,
        Fumbled,
    }
}
