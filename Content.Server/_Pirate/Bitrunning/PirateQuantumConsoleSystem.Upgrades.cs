// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Stacks;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateQuantumConsoleSystem
{
    [Dependency] private readonly SharedStackSystem _stacks = default!;

    private void InitializeUpgrades()
    {
        SubscribeLocalEvent<PirateQuantumServerComponent, InteractUsingEvent>(OnUpgrade);
        SubscribeLocalEvent<PirateQuantumServerComponent, ExaminedEvent>(OnExamine);
    }

    private static int Rating(PirateQuantumServerComponent server)
        => server.Capacitor + server.Scanner + server.Servos;

    private void OnExamine(Entity<PirateQuantumServerComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Describe(ent.Comp));
    }

    private static string Describe(PirateQuantumServerComponent server)
        => Loc.GetString("pirate-quantum-server-parts", ("scanner", server.Scanner),
            ("cooldown", (int) PirateBitrunningSystem.Cooldown(server.Capacitor).TotalSeconds),
            ("protection", server.Servos * 10));

    private void OnUpgrade(Entity<PirateQuantumServerComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || TerminatingOrDeleted(args.Used) || EntityManager.IsQueuedForDeletion(args.Used))
            return;

        // Pirate has single-tier stock parts. Each installed part raises one of Nova's ratings by one.
        var server = ent.Comp;
        var part = MetaData(args.Used).EntityPrototype?.ID;
        var full = part switch
        {
            "AnomalyScanner" => server.Scanner >= 4,
            "PartCapacitor" => server.Capacitor >= 4,
            "MicroManipulatorStockPart" => server.Servos >= 8,
            _ => (bool?) null,
        };
        if (full == null)
            return;

        args.Handled = true;
        if (full.Value || _bitrunning.ActiveConsole != null)
        {
            _popup.PopupEntity(Loc.GetString(full.Value ? "pirate-quantum-upgrade-full" : "pirate-quantum-upgrade-busy"),
                ent.Owner, args.User);
            return;
        }

        if (TryComp<StackComponent>(args.Used, out var stack))
        {
            if (!_stacks.TryUse((args.Used, stack), 1))
                return;
        }
        else
            QueueDel(args.Used);

        switch (part)
        {
            case "AnomalyScanner":
                server.Scanner++;
                break;
            case "PartCapacitor":
                server.Capacitor++;
                break;
            case "MicroManipulatorStockPart":
                server.Servos++;
                break;
        }

        UpdateAllConnections();
        UpdateAllConsoles();
        _popup.PopupEntity(Describe(server), ent.Owner, args.User);
    }
}
