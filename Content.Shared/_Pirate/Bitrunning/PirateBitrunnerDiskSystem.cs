using Content.Shared.Interaction.Events;

namespace Content.Shared._Pirate.Bitrunning;

public sealed class PirateBitrunnerDiskSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PirateBitrunnerDiskComponent, UseInHandEvent>(OnUseInHand);
    }

    private void OnUseInHand(Entity<PirateBitrunnerDiskComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.Choices.Count == 0)
            return;

        var index = ent.Comp.Selected == null ? 0 : ent.Comp.Choices.IndexOf(ent.Comp.Selected);
        index = (index + 1) % ent.Comp.Choices.Count;
        ent.Comp.Selected = ent.Comp.Choices[index];
        Dirty(ent);
        _metaData.SetEntityDescription(ent.Owner,
            Loc.GetString("pirate-bitrunner-disk-selected", ("selection", ent.Comp.Selected)));
        args.Handled = true;
    }
}
