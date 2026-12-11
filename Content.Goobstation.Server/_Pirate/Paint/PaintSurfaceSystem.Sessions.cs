// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Goobstation.Shared.Paint;
using Content.Server._Pirate.Paint;
using Content.Shared._Pirate.Paint;
using Content.Shared.Ghost;
using Content.Shared.IdentityManagement;
using Robust.Shared.Player;

namespace Content.Goobstation.Server.Paint;

public sealed partial class PaintSurfaceSystem
{
    private readonly Dictionary<EntityUid, CollaborativeCanvas> _sessions = new();
    private readonly HashSet<int> _layerPixels = new();
    private TimeSpan _nextSessionUpdate;

    // The flat image can look blank while the artists still have hidden layers.
    internal bool HasActiveSession(EntityUid canvas) => _sessions.ContainsKey(canvas);

    private bool CanParticipate(EntityUid user)
    {
        return HasComp<ActorComponent>(user) && !HasComp<GhostComponent>(user);
    }

    private void OnSessionOpened(EntityUid uid, PaintSurfaceComponent comp, BoundUIOpenedEvent args)
    {
        if (!Equals(args.UiKey, PaintUiKey.Key) || !CanParticipate(args.Actor) ||
            !_sessions.TryGetValue(uid, out var session))
            return;

        session.Open(GetNetEntity(args.Actor), Name(Identity.Entity(args.Actor, EntityManager)));
        _ui.SetUiState(uid, PaintUiKey.Key, session.State());
    }

    private void OnArtistDetached(PlayerDetachedEvent args)
    {
        if (_sessions.Count == 0)
            return;

        // Detaching normally keeps UIs open. Close only shared canvases to start the grace period.
        foreach (var (canvas, key) in _ui.GetActorUis(args.Entity).ToArray())
        {
            if (key is PaintUiKey.Key && HasActiveSession(canvas))
                _ui.CloseUi(canvas, key, args.Entity);
        }
    }

    private void CloseSessionMember(EntityUid uid, EntityUid user)
    {
        if (!_sessions.TryGetValue(uid, out var session) || TerminatingOrDeleted(uid))
            return;

        session.Close(GetNetEntity(user), Timing.RealTime);
        _ui.SetUiState(uid, PaintUiKey.Key, session.State());
    }

    private void EndSession(EntityUid canvas)
    {
        if (_sessions.Remove(canvas))
            _ui.SetUiState(canvas, PaintUiKey.Key, new PaintSessionState());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = Timing.RealTime;
        if (_sessions.Count == 0 || now < _nextSessionUpdate)
            return;

        _nextSessionUpdate = now + TimeSpan.FromSeconds(1);
        foreach (var (canvas, session) in _sessions)
        {
            if (!session.Expire(now))
                continue;

            if (!session.Host.Valid)
                EndSession(canvas);
            else
                _ui.SetUiState(canvas, PaintUiKey.Key, session.State());
        }
    }

    private void OnSessionAction(Entity<PaintSurfaceComponent> ent, ref PaintSessionMessage args)
    {
        var user = args.Actor;
        if (ent.Comp.Finished || !ent.Comp.AllowFinish || ent.Comp.Image is not { } image ||
            !HasComp<PaintCanvasVisualsComponent>(ent) || !CanParticipate(user) ||
            !_ui.IsUiOpen(ent.Owner, PaintUiKey.Key, user) || !CheckRate(user))
            return;

        if (args.Action == PaintSessionAction.Start)
        {
            if (_sessions.ContainsKey(ent.Owner) || !TryGetActiveTool(user, out _))
                return;

            // Converting the image clears the solo undo stacks. Leave them intact while
            // another painter still has unsaved strokes in an open editor.
            foreach (var viewer in _ui.GetActors(ent.Owner, PaintUiKey.Key))
            {
                if (viewer != user && _unlogged.ContainsKey((ent.Owner, viewer)))
                {
                    _popup.PopupEntity(Loc.GetString("paint-session-busy"), user, user);
                    return;
                }
            }

            // Keep the existing art as the first layer. Unpainted cells remain transparent.
            var initial = new Color[image.Pixels.Length];
            for (var i = 0; i < initial.Length; i++)
            {
                if (image.Pixels[i] != 0)
                    initial[i] = image.GetPixel(i);
            }

            var created = new CollaborativeCanvas(GetNetEntity(user), Name(Identity.Entity(user, EntityManager)),
                image.Palette[0], initial);
            foreach (var viewer in _ui.GetActors(ent.Owner, PaintUiKey.Key))
            {
                if (CanParticipate(viewer))
                    created.Open(GetNetEntity(viewer), Name(Identity.Entity(viewer, EntityManager)));
            }

            _sessions.Add(ent.Owner, created);
            ClearUndo(ent.Owner);
            _ui.SetUiState(ent.Owner, PaintUiKey.Key, created.State());
            return;
        }

        if (!_sessions.TryGetValue(ent.Owner, out var session) ||
            !session.Apply(GetNetEntity(user), args, Timing.RealTime, out var redraw))
            return;

        if (redraw)
            CompositeLayers(ent, image, session, true);

        _ui.SetUiState(ent.Owner, PaintUiKey.Key, session.State());
    }

    private int StrokeLayer(Entity<PaintSurfaceComponent> ent, CollaborativeCanvas session, EntityUid user,
        PaintStrokeMessage stroke, Color color)
    {
        if (ent.Comp.Image is not { } image || !CanParticipate(user) ||
            !_ui.IsUiOpen(ent.Owner, PaintUiKey.Key, user))
            return 0;

        _layerPixels.Clear();
        PaintBrush.Rasterize(stroke.Points, stroke.Shape, stroke.BrushSize, stroke.Style, stroke.Sequence,
            image.Size, _layerPixels);
        var changed = session.Stroke(GetNetEntity(user), stroke.StrokeId, stroke.Erase ? default : color, _layerPixels);
        if (changed > 0)
            CompositeLayers(ent, image, session, false);

        return changed;
    }

    private void UndoLayer(Entity<PaintSurfaceComponent> ent, CollaborativeCanvas session, EntityUid user)
    {
        _layerPixels.Clear();
        if (ent.Comp.Image is { } image && CanParticipate(user) &&
            _ui.IsUiOpen(ent.Owner, PaintUiKey.Key, user) && session.Undo(GetNetEntity(user), _layerPixels))
            CompositeLayers(ent, image, session, false);
    }

    // Only the flat image goes to the world, the photocopier and admin logs. Ordinary strokes
    // still send the existing 16x16 chunk deltas, irrespective of the number of artists.
    private void CompositeLayers(Entity<PaintSurfaceComponent> ent, PaintImage image, CollaborativeCanvas session,
        bool all)
    {
        var tick = Timing.CurTick;
        if (all)
        {
            // Reclaim palette entries consumed by previous opacity settings.
            image.Palette.RemoveRange(1, image.Palette.Count - 1);
            for (var pixel = 0; pixel < image.Pixels.Length; pixel++)
                image.Pixels[pixel] = image.FindOrAddColor(session.Composite(pixel), out _);

            ent.Comp.PaletteModified = tick;
            Array.Fill(ent.Comp.ChunkModified, tick);
        }
        else
        {
            foreach (var pixel in _layerPixels)
            {
                var entry = image.FindOrAddColor(session.Composite(pixel), out var added);
                if (added)
                    ent.Comp.PaletteModified = tick;

                if (entry == image.Pixels[pixel])
                    continue;

                image.Pixels[pixel] = entry;
                ent.Comp.ChunkModified[PaintChunks.ChunkOf(image.Size, pixel)] = tick;
            }
        }

        Dirty(ent);
    }
}
