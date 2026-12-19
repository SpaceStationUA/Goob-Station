// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Antag;
using Content.Server.GameTicking.Rules;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Antag.WizardDuel;

public sealed class WizardDuelSpawnsSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WizardDuelSpawnsComponent, AntagSelectLocationEvent>(OnSelectLocation,
            after: new[] { typeof(RuleGridsSystem) });
    }

    private void OnSelectLocation(Entity<WizardDuelSpawnsComponent> ent, ref AntagSelectLocationEvent args)
    {
        // Each school has a unique ghost spawner. Keep the same seat for its preview and the eventual player.
        if (args.SpawnerPrototype is not { } school || args.Coordinates.Count == 0)
            return;

        var seats = ent.Comp.BySchool;
        if (!seats.TryGetValue(school, out var seat) || !args.Coordinates.Contains(seat))
        {
            var available = args.Coordinates.FindAll(point => !seats.ContainsValue(point));
            if (available.Count == 0)
                return;

            seats[school] = seat = _random.Pick(available);
        }

        args.Coordinates.Clear();
        args.Coordinates.Add(seat);
    }
}
