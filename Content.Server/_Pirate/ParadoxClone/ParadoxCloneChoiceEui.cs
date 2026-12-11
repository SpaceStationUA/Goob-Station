// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Antag.Components;
using Content.Server.EUI;
using Content.Server.GameTicking.Rules;
using Content.Shared._Pirate.ParadoxClone;
using Content.Shared.Eui;

namespace Content.Server._Pirate.ParadoxClone;

internal sealed class ParadoxCloneChoiceEui(
    ParadoxCloneRuleSystem system,
    EntityUid spawner,
    EntityUid rule,
    EntityUid ghost,
    AntagSelectionDefinition definition) : BaseEui
{
    internal readonly EntityUid Spawner = spawner;
    internal readonly EntityUid Rule = rule;
    internal readonly EntityUid Ghost = ghost;
    internal readonly AntagSelectionDefinition Definition = definition;
    internal readonly ParadoxOriginals Originals = new();

    public override void Opened() => StateDirty();

    public override EuiStateBase GetNewState() => Originals.State;

    public override void HandleMessage(EuiMessageBase msg)
    {
        switch (msg)
        {
            case ChooseParadoxSide side when Originals.State.Names == null:
                system.Choose(this, side.Hostile);
                break;
            case ChooseParadoxOriginal select when Originals.TryGet(select, out var original):
                system.Choose(this, false, original);
                break;
            default:
                base.HandleMessage(msg);
                break;
        }
    }

    public override void Closed() => system.ChoiceClosed(this);
}

// Only names and indices cross the network. Each index refers to one mind in one body.
internal readonly record struct ParadoxOriginal(EntityUid Mind, EntityUid Body, string Name);

internal sealed class ParadoxOriginals
{
    private List<ParadoxOriginal> _originals = [];
    public ParadoxCloneChoiceState State { get; private set; } = new(null, 0);

    public void Set(List<ParadoxOriginal> originals)
    {
        _originals = originals;
        _originals.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        // Reserve real names first, including ones that already have a numeric suffix.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var original in _originals)
            counts[original.Name] = 0;

        var names = new string[_originals.Count];
        for (var i = 0; i < names.Length; i++)
        {
            var name = _originals[i].Name;
            var count = counts[name];
            do
            {
                count++;
                names[i] = count == 1 ? name : $"{name} ({count})";
            } while (count > 1 && counts.ContainsKey(names[i]));

            counts[name] = count;
        }

        State = new ParadoxCloneChoiceState(names, State.Revision + 1);
    }

    public bool TryGet(ChooseParadoxOriginal choice, out ParadoxOriginal original)
    {
        original = default;
        if (choice.Revision != State.Revision || choice.Index < 0 || choice.Index >= _originals.Count)
            return false;

        original = _originals[choice.Index];
        return true;
    }
}
