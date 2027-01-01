// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.IO;
using Content.Client.Clickable;
using Content.Shared._Pirate.CustomMarkings;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Pirate.CustomMarkings;

/// <summary>Client-local art shared across reconnects. Approval is still per connection.</summary>
public sealed class CustomMarkingResources : BaseResource
{
    public static readonly ResPath Prefix = ResPath.Root / "WFCustomMarkings";
    public const string State = "art";

    private sealed class Sheet(byte[] png, int[]? times, byte[]? erase, Vector2i size, bool pingPong)
    {
        public readonly byte[] Png = png;
        public readonly int[]? Times = times;
        public readonly byte[]? Erase = erase;
        public readonly Vector2i Size = size;
        public readonly bool PingPong = pingPong;
        public RSI? Sprite;
    }

    private readonly Dictionary<string, Sheet> _sheets = new();
    private IResourceCache _cache = default!;
    private IClickMapManager _clickMaps = default!;

    public static CustomMarkingResources For(IResourceCache resources)
        => resources.GetResource<CustomMarkingResources>(Prefix, false);

    public override void Load(IDependencyCollection dependencies, ResPath path)
    {
        _cache = dependencies.Resolve<IResourceCache>();
        _clickMaps = dependencies.Resolve<IClickMapManager>();
    }

    public static ResPath PathFor(string name) => Prefix / $"{name}.rsi";

    public void Store(string name, byte[] png, int[]? frameTimes = null, byte[]? erase = null, Vector2i? size = null, bool pingPong = false)
    {
        // Names are content hashes, including the timing and erase mask.
        if (_sheets.ContainsKey(name))
            return;

        var times = frameTimes is { Length: > 1 } ? frameTimes.AsSpan().ToArray() : null;
        var mask = erase is { Length: CustomMarkingRules.EraseBytes } && CustomMarkingErase.Any(erase)
            ? erase.AsSpan().ToArray()
            : null;
        var frame = size ?? new Vector2i(CustomMarkingRules.FrameSize, CustomMarkingRules.FrameSize);
        _sheets.Add(name, new Sheet(png, times, mask, frame, pingPong && times is { Length: > 2 }));
    }

    public RSI GetSprite(string name)
    {
        var sheet = _sheets[name];
        if (sheet.Sprite != null)
            return sheet.Sprite;

        // RSI states are created by the engine. Load an independent copy of the matching
        // four-direction template, never modify a shared state or mount a content root.
        var frames = sheet.Times?.Length ?? 1;
        var count = sheet.PingPong ? frames * 2 - 2 : frames;
        var size = sheet.Size;
        using var stream = new MemoryStream(sheet.Png, false);
        using var image = Image.Load<Rgba32>(stream);
        if (frames > CustomMarkingRules.MaxFrames || image.Width != size.X * 2 || image.Height != size.Y * 2 * frames)
            throw new InvalidDataException("Invalid custom marking sheet dimensions.");

        var resource = new RSIResource();
        resource.Load(IoCManager.Instance!, new ResPath($"/Textures/_Pirate/CustomMarkings/Frames{count}.rsi"));
        var state = resource.RSI[State];
        var path = PathFor(name);
        var texture = Texture.LoadFromImage(image, path.ToString());
        var placeholder = state.Icons[0][0].SourceTexture;
        var offsets = new Vector2i[CustomMarkingRules.Facings][];
        state.TotalDelay = 0;
        for (var i = 0; i < count; i++)
        {
            // The return leg shares the original atlas cells, without duplicating the endpoints.
            var frame = i < frames ? i : count - i;
            if (sheet.Times != null)
                state.Delays[i] = sheet.Times[frame] / 1000f;
            state.TotalDelay += state.Delays[i];
            for (var dir = 0; dir < offsets.Length; dir++)
            {
                var cell = dir * frames + frame;
                var pos = new Vector2i(cell % 2 * size.X, cell / 2 * size.Y);
                offsets[dir] ??= new Vector2i[count];
                offsets[dir][i] = pos;
                state.Icons[dir][i] = new AtlasTexture(texture, UIBox2.FromDimensions(pos, size));
            }
        }

        (placeholder as IDisposable)?.Dispose();
        _clickMaps.RegisterMarking(resource.RSI, image, offsets);
        _cache.CacheResource(path, resource);

        // A mask can be larger than the standard humanoid sprite.
        if (size == resource.RSI.Size)
            return sheet.Sprite = resource.RSI;

        var mask = new RSI(size, path);
        mask.AddState(state);
        return sheet.Sprite = mask;
    }

    public void Remove(string name)
    {
        if (_sheets.Remove(name, out var sheet) && sheet.Sprite != null)
            _clickMaps.RemoveMarking(sheet.Sprite[State].RSI);
    }

    public bool Has(string name) => _sheets.ContainsKey(name);

    public bool TryGetPng(string name, [NotNullWhen(true)] out byte[]? png)
    {
        png = _sheets.GetValueOrDefault(name)?.Png.AsSpan().ToArray();
        return png != null;
    }

    public bool TryGetPng(RSI sprite, [NotNullWhen(true)] out byte[]? png)
    {
        foreach (var sheet in _sheets.Values)
        {
            if (sheet.Sprite != sprite)
                continue;

            png = sheet.Png.AsSpan().ToArray();
            return true;
        }

        png = null;
        return false;
    }

    public int[]? GetFrameTimes(string name)
        => _sheets.GetValueOrDefault(name)?.Times?.AsSpan().ToArray();

    public bool GetPingPong(string name) => _sheets.GetValueOrDefault(name)?.PingPong ?? false;

    public bool TryGetErase(string name, [NotNullWhen(true)] out byte[]? erase)
    {
        erase = _sheets.GetValueOrDefault(name)?.Erase?.AsSpan().ToArray();
        return erase != null;
    }
}
