// SPDX-License-Identifier: AGPL-3.0-or-later
// Starlight #5136 and #5442, originally Cosmatic Drift #517.

using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Shared.Administration;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Administration.DamageAlerts;

public sealed class AdminDamageAlertSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AdminDamageMarkerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<AdminNotifyOnDamageComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<DamageableComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnMapInit(Entity<AdminDamageMarkerComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        var structure = SpawnAtPosition(ent.Comp.Proto, xform.Coordinates, ent.Comp.Overrides);
        _transform.SetLocalRotation(structure, xform.LocalRotation);
        QueueDel(ent);
    }

    // Allow the same alerts on existing maps without replacing a window or changing its durability.
    private void OnGetVerbs(Entity<DamageableComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!TryComp<ActorComponent>(args.User, out var actor) ||
            !_admins.HasAdminFlag(actor.PlayerSession, AdminFlags.Admin | AdminFlags.Adminchat))
            return;

        var watching = HasComp<AdminNotifyOnDamageComponent>(ent);
        args.Verbs.Add(new Verb
        {
            Category = VerbCategory.Admin,
            Text = Loc.GetString(watching ? "pirate-admin-unwatch-damage" : "pirate-admin-watch-damage"),
            Impact = LogImpact.Low,
            Act = () =>
            {
                if (watching)
                    RemComp<AdminNotifyOnDamageComponent>(ent);
                else
                    EnsureComp<AdminNotifyOnDamageComponent>(ent);
            },
        });
    }

    private void OnDamage(Entity<AdminNotifyOnDamageComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || _timing.CurTime < ent.Comp.NextAlert)
            return;

        ent.Comp.NextAlert = _timing.CurTime + ent.Comp.NotifyCooldown;
        var position = _transform.TryGetMapOrGridCoordinates(ent, out var coords)
            ? coords.Value.ToString()
            : Loc.GetString("pirate-admin-damage-unknown");
        var message = Loc.GetString("pirate-admin-damage-alert",
            ("object", ToPrettyString(ent.Owner, null).ToString()), ("position", position));
        var links = $"[cmdlink=\"{Loc.GetString("pirate-admin-damage-object")}\" command=\"tpto {GetNetEntity(ent)}\"/]";
        if (args.Origin is { } source && Exists(source))
        {
            // The player-specific overload also exposes antagonist status to alert recipients.
            message = Loc.GetString("pirate-admin-damage-with-source",
                ("message", message), ("source", ToPrettyString(source, null).ToString()));
            links += $"  [cmdlink=\"{Loc.GetString("pirate-admin-damage-source")}\" command=\"tpto {GetNetEntity(source)}\"/]";
        }

        _chat.SendAdminAlert(message);
        _chat.SendAdminAlertNoFormatOrEscape(links);
    }
}
