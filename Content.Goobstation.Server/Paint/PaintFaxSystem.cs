using Content.Goobstation.Shared.Fax;
using Content.Goobstation.Shared.Paint;
using Content.Shared.Popups;

namespace Content.Goobstation.Server.Paint;

public sealed partial class PaintFaxSystem : EntitySystem
{
    [Dependency] private PaintSurfaceSystem _paint = default!; // Pirate: preserve hidden layers.
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PaintSurfaceComponent, GettingFaxedCopiedEvent>(OnFaxCopied);
        SubscribeLocalEvent<PaintSurfaceComponent, GettingFaxedSentEvent>(OnFaxSent);
    }

    private void OnFaxCopied(Entity<PaintSurfaceComponent> ent, ref GettingFaxedCopiedEvent args)
    {
        if (!_paint.HasActiveSession(ent.Owner) && !HasDrawing(ent.Comp)) // Pirate: paper drawings
            return; // Pirate: paper drawings

        args.Handled = true;

        if (args.Args.Actor.IsValid())
            _popup.PopupEntity(Loc.GetString("paint-fax-use-photocopier"), args.Fax, args.Args.Actor);
    }

    private void OnFaxSent(Entity<PaintSurfaceComponent> ent, ref GettingFaxedSentEvent args)
    {
        if (!_paint.HasActiveSession(ent.Owner) && !HasDrawing(ent.Comp)) // Pirate: paper drawings
            return; // Pirate: paper drawings

        args.Handled = true;

        if (args.Args.Actor.IsValid())
            _popup.PopupEntity(Loc.GetString("paint-fax-use-photocopier"), args.Fax, args.Args.Actor);
    }

    #region Pirate: paper drawings
    private static bool HasDrawing(PaintSurfaceComponent surface)
    {
        if (surface.Image is not { } image)
            return false;

        // Palette entry zero represents the untouched surface.
        foreach (var pixel in image.Pixels)
        {
            if (pixel != 0)
                return true;
        }

        return false;
    }
    #endregion
}
