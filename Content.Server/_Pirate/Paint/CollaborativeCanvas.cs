// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from ADT CanvasSessionSystem.Members and CanvasSessionSystem.Layers.
// The in-round canvas uses character entities, keeping player account identifiers off the UI.

using System.Linq;
using Content.Shared._Pirate.Paint;
using static Content.Shared._Pirate.Paint.PaintSessionAction;
using static Content.Shared._Pirate.Paint.PaintSessionState;

namespace Content.Server._Pirate.Paint;

public sealed class CollaborativeCanvas
{
    private const int MaxRefusals = 3;
    private const int MaxUndoSteps = 20;
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RequestLifetime = TimeSpan.FromSeconds(60);

    private readonly Dictionary<NetEntity, Member> _members = new();
    private readonly List<Layer> _layers = new();
    private readonly int _size;
    private readonly Color _background;
    private int _nextId;

    public NetEntity Host { get; private set; }

    public CollaborativeCanvas(NetEntity host, string name, Color background, Color[] initial)
    {
        _size = initial.Length;
        _background = background;
        Host = host;
        Open(host, name);
        _members[host].Editor = true;
        AddLayer(host, _members[host], initial);
    }

    public void Open(NetEntity user, string name)
    {
        if (!_members.TryGetValue(user, out var member))
            _members.Add(user, member = new Member());

        member.Name = name;
        member.Expires = null;
    }

    public void Close(NetEntity user, TimeSpan now)
    {
        if (!_members.TryGetValue(user, out var member))
            return;

        member.Expires = now + Grace;
        member.Request = PaintRequest.None;
        member.Undo.Clear();
        if (!member.Editor && member.Refusals == 0)
            _members.Remove(user);
    }

    public bool Expire(TimeSpan now)
    {
        var changed = false;
        foreach (var member in _members.Values)
        {
            if (member.Request != PaintRequest.None && now >= member.RequestExpires)
            {
                member.Request = PaintRequest.None;
                changed = true;
            }

            if (member.Cooldown != null && now >= member.Cooldown)
            {
                member.Cooldown = null;
                changed = true;
            }

            if (member.Editor && member.Expires <= now)
            {
                member.Editor = false;
                changed = true;
            }
        }

        if (!_members[Host].Editor)
        {
            Host = _members.FirstOrDefault(pair => pair.Value is { Editor: true, Expires: null }).Key;
            changed = true;
        }

        return changed;
    }

    public PaintSessionState State()
    {
        return new PaintSessionState
        {
            Host = Host,
            Members = _members.Where(p => p.Value.Editor || p.Value.Expires == null)
                .Select(p => new PaintParticipant(p.Key, p.Value.Name, p.Value.Expires == null, p.Value.Editor,
                    p.Value.Request, p.Value.CanRequest, p.Value.Selected)).ToArray(),
            Layers = _layers.Select(l => new PaintLayerInfo(l.Id, l.Owner, l.Artist, l.Name, l.Visible, l.Opacity)).ToArray(),
        };
    }

    public string Artists()
    {
        return string.Join(", ", _layers.Where(l => l.Visible && l.Opacity > 0 && l.Pixels.Any(p => p.A > 0))
            .Select(l => l.Artist).Prepend(_members[Host].Name).Distinct());
    }

    public bool Apply(NetEntity user, PaintSessionMessage action, TimeSpan now, out bool redraw)
    {
        redraw = false;
        if (!_members.TryGetValue(user, out var actor) || actor.Expires != null)
            return false;

        var host = user == Host;
        var target = host ? action.Target : user;
        _members.TryGetValue(target, out var other);
        var full = _members.Values.Count(m => m.Editor) >= MaxEditors ||
                   _layers.Count >= MaxLayers && _layers.All(l => l.Owner != target);
        switch (action.Action)
        {
            case Request when !actor.Editor && actor.CanRequest && actor.Request == PaintRequest.None && !full:
                actor.Request = PaintRequest.Requested;
                actor.RequestExpires = now + RequestLifetime;
                return true;
            case Invite when host && other is { Editor: false, Expires: null, Request: PaintRequest.None } && !full:
                other.Request = PaintRequest.Invited;
                other.RequestExpires = now + RequestLifetime;
                return true;
            case Cancel when !host && actor.Request == PaintRequest.Requested:
                actor.Request = PaintRequest.None;
                return true;
            case Accept:
            case Decline:
                if (other == null || other.Expires != null || now >= other.RequestExpires ||
                    other.Request != (host ? PaintRequest.Requested : PaintRequest.Invited))
                    return false;

                if (action.Action == Decline)
                {
                    other.Request = PaintRequest.None;
                    if (host)
                        other.Refuse(now);
                    return true;
                }

                if (full || other.Editor)
                    return false;

                var existing = _layers.Find(l => l.Owner == target);
                other.Request = PaintRequest.None;
                other.Editor = true;
                if (existing != null)
                    other.Selected = existing.Id;
                else
                    AddLayer(target, other, new Color[_size]);
                return true;
            case Transfer when host && target != user && other is { Editor: true, Expires: null }:
                Host = target;
                return true;
            case Remove when host && target != user && other is { Editor: true }:
                other.Refuse(now);
                other.Editor = false;
                other.Undo.Clear();
                return true;
            case Leave when !host && actor.Editor:
                actor.Editor = false;
                actor.Undo.Clear();
                return true;
        }

        if (!actor.Editor)
            return false;

        if (action.Action == Create)
        {
            if (_layers.Count >= MaxLayers || _layers.Count(l => l.Owner == user) >= MaxLayersPerMember)
                return false;

            AddLayer(user, actor, new Color[_size]);
            return true;
        }

        var index = _layers.FindIndex(l => l.Id == action.Layer);
        if (index < 0)
            return false;

        var layer = _layers[index];
        var mine = layer.Owner == user;
        switch (action.Action)
        {
            case Select when mine:
                actor.Selected = layer.Id;
                return true;
            case Rename when mine:
                if (string.IsNullOrWhiteSpace(action.Name) || action.Name.Length > MaxNameLength ||
                    action.Name.Any(char.IsControl))
                    return false;

                layer.Name = action.Name.Trim();
                return true;
            case Opacity when mine && action.Opacity <= 100 && action.Opacity != layer.Opacity:
                layer.Opacity = action.Opacity;
                break;
            case Toggle when mine || host:
                layer.Visible = !layer.Visible;
                break;
            case Raise when mine && index + 1 < _layers.Count:
                (_layers[index], _layers[index + 1]) = (_layers[index + 1], layer);
                break;
            case Lower when mine && index > 0:
                (_layers[index], _layers[index - 1]) = (_layers[index - 1], layer);
                break;
            case Delete when mine || host:
                _layers.RemoveAt(index);
                if (_members.TryGetValue(layer.Owner, out var owner))
                {
                    owner.Undo.RemoveAll(step => step.Layer == layer);
                    if (owner.Selected == layer.Id)
                        owner.Selected = _layers.FindLast(l => l.Owner == layer.Owner)?.Id ?? 0;
                }
                break;
            default:
                return false;
        }

        redraw = true;
        return true;
    }

    private void AddLayer(NetEntity user, Member member, Color[] pixels)
    {
        member.Selected = ++_nextId;
        _layers.Add(new Layer(member.Selected, user, member.Name, pixels));
    }

    public int Stroke(NetEntity user, int strokeId, Color paint, HashSet<int> pixels)
    {
        if (!_members.TryGetValue(user, out var member) || !member.Editor || member.Expires != null ||
            _layers.Find(l => l.Id == member.Selected && l.Owner == user) is not { Visible: true } layer)
            return 0;

        var undo = member.Undo;
        var step = undo.Count > 0 ? undo[^1] : null;
        var changed = 0;
        foreach (var pixel in pixels)
        {
            var previous = layer.Pixels[pixel];
            if (previous == paint)
                continue;

            if (step == null || step.Id != strokeId || step.Layer != layer)
            {
                step = new Step(strokeId, layer);
                undo.Add(step);
                if (undo.Count > MaxUndoSteps)
                    undo.RemoveAt(0);
            }

            step.Original.TryAdd(pixel, previous);
            layer.Pixels[pixel] = paint;
            changed++;
        }

        return changed;
    }

    public bool Undo(NetEntity user, HashSet<int> pixels)
    {
        if (!_members.TryGetValue(user, out var member) || !member.Editor || member.Expires != null ||
            member.Undo.Count == 0)
            return false;

        var last = member.Undo[^1];
        member.Undo.RemoveAt(member.Undo.Count - 1);
        foreach (var (pixel, color) in last.Original)
        {
            last.Layer.Pixels[pixel] = color;
            pixels.Add(pixel);
        }

        return true;
    }

    public Color Composite(int pixel)
    {
        var color = _background;
        foreach (var layer in _layers)
        {
            if (!layer.Visible || layer.Opacity == 0 || layer.Pixels[pixel].A == 0)
                continue;

            color = Color.InterpolateBetween(color, layer.Pixels[pixel], layer.Opacity / 100f);
        }

        return color;
    }

    private sealed class Member
    {
        public string Name = string.Empty;
        public bool Editor;
        public int Selected;
        public TimeSpan? Expires;
        public PaintRequest Request;
        public TimeSpan RequestExpires;
        public TimeSpan? Cooldown;
        public int Refusals;
        public readonly List<Step> Undo = new();
        public bool CanRequest => Cooldown == null && Refusals < MaxRefusals;

        public void Refuse(TimeSpan now)
        {
            Refusals++;
            Cooldown = now + RequestLifetime;
        }
    }

    private sealed class Layer(int id, NetEntity owner, string artist, Color[] pixels)
    {
        public readonly int Id = id;
        public readonly NetEntity Owner = owner;
        public readonly string Artist = artist;
        public readonly Color[] Pixels = pixels;
        public string Name = string.Empty;
        public bool Visible = true;
        public byte Opacity = 100;
    }

    private sealed class Step(int id, Layer layer)
    {
        public readonly int Id = id;
        public readonly Layer Layer = layer;
        public readonly Dictionary<int, Color> Original = new();
    }
}
