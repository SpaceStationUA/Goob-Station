using Content.Shared._Pirate.Crayon;
using Content.Shared._Pirate.Paper;
using Content.Shared._Pirate.PersistentText;
using Content.Shared.Crayon;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.UserInterface;

namespace Content.Goobstation.Shared.Paint;

public sealed partial class PaperDrawingSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private PaperSystem _paper = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PaperComponent, PaperDrawingAttemptEvent>(OnPaperDrawingAttempt);
    }

    private void OnPaperDrawingAttempt(Entity<PaperComponent> ent, ref PaperDrawingAttemptEvent args)
    {
        if (args.Handled
            || !HasComp<PaintSurfaceComponent>(ent)
            || !HasComp<PaintToolComponent>(args.Used))
            return;

        if (ent.Comp.StampedBy.Count > 0 || ent.Comp.EditingDisabled)
        {
            _popup.PopupClient(Loc.GetString("paper-tamper-proof-modified-message"), ent.Owner, args.User);
            args.Handled = true;
            return;
        }

        if (TryComp<PersistentTextComponent>(ent, out var persistentText)
            && !CanDraw(ent.Owner, persistentText, args.User))
        {
            _popup.PopupClient(Loc.GetString("persistent-text-cant-write"), ent.Owner, args.User);
            args.Handled = true;
            return;
        }

        if (!_ui.HasUi(ent.Owner, PaintUiKey.Key))
            return;

        // Apply crayon restrictions even when the tool opens the painting UI.
        if (HasComp<CrayonComponent>(args.Used))
        {
            var attempt = new CrayonDrawAttemptEvent(args.User);
            RaiseLocalEvent(args.Used, ref attempt);
            if (attempt.Cancelled)
            {
                args.Handled = true;
                return;
            }
        }

        _ui.OpenUi(ent.Owner, PaintUiKey.Key, args.User);
        args.Handled = true;
    }

    private bool CanDraw(EntityUid uid, PersistentTextComponent persistentText, EntityUid user)
    {
        return _paper.CanWritePredicted(uid, persistentText, user);
    }
}
