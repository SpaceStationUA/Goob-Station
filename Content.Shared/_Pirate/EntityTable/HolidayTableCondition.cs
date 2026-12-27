// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.EntityTable.EntitySelectors;
using Robust.Shared.Prototypes;

namespace Content.Shared.EntityTable.Conditions;

// Both sides load the event table, but only the server knows the active holidays.
public sealed partial class HolidayTableCondition : EntityTableCondition
{
    [DataField]
    public List<string> Holidays = [];

    protected override bool EvaluateImplementation(EntityTableSelector root,
        IEntityManager entMan,
        IPrototypeManager proto,
        EntityTableContext ctx)
    {
        var ev = new HolidayTableCheckEvent(Holidays);
        entMan.EventBus.RaiseEvent(EventSource.Local, ev);
        return ev.Active;
    }
}

public sealed class HolidayTableCheckEvent(List<string> holidays) : EntityEventArgs
{
    public readonly List<string> Holidays = holidays;
    public bool Active;
}
