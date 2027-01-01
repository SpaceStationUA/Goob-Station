using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Popups;
using Content.Shared.UserInterface;

namespace Content.Client._Pirate.Computers.QuantumConsole;

public sealed class PirateQuantumConsoleSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateQuantumConsoleComponent, ActivatableUIOpenAttemptEvent>(OnUiOpenAttempt);
    }

    private void OnUiOpenAttempt(Entity<PirateQuantumConsoleComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || ent.Comp.Connected)
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString("pirate-quantum-console-no-server"), ent.Owner, args.User, PopupType.MediumCaution);
    }
}
