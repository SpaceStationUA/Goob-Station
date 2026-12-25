using Content.Server.Chat.Managers;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Radio.Components;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.Newbies;

public sealed class NoviceMarkSystem : EntitySystem
{
    private const string NeckSlot = "neck";

    private static readonly EntProtoId NoviceMarkPrototype = "ClothingNeckNoviceMark";

    private static readonly TimeSpan NovicePlaytimeThreshold = TimeSpan.FromHours(24);

    private static readonly EntProtoId GreetingKey = "PirateGreetingKey";

    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly PlayTimeTrackingManager _playTimeTracking = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        var novice = _playTimeTracking.GetOverallPlaytime(args.Player) < NovicePlaytimeThreshold;
        InstallGreetingKey(args, novice);
        if (!novice)
            return;

        if (_inventory.TryGetSlotEntity(args.Mob, NeckSlot, out var neckItem))
        {
            if (TryComp<MetaDataComponent>(neckItem, out var meta) &&
                meta.EntityPrototype?.ID == NoviceMarkPrototype.Id)
                return;

            _inventory.SpawnItemOnEntity(args.Mob, NoviceMarkPrototype);
            return;
        }

        if (_inventory.SpawnItemInSlot(args.Mob, NeckSlot, NoviceMarkPrototype, silent: true, force: true))
            return;

        _inventory.SpawnItemOnEntity(args.Mob, NoviceMarkPrototype);
    }

    // Use the same removable key for automatic access and volunteers' optional trinket.
    private void InstallGreetingKey(PlayerSpawnCompleteEvent args, bool novice)
    {
        if (!_inventory.TryGetSlotEntity(args.Mob, "ears", out var ears) ||
            !HasComp<HeadsetComponent>(ears) ||
            !TryComp<EncryptionKeyHolderComponent>(ears, out var holder) ||
            !holder.Channels.Contains("Common") ||
            holder.Channels.Contains("PirateGreeting"))
            return;

        EntityUid? chosen = null;
        if (_inventory.TryGetSlotEntity(args.Mob, "back", out var bag) &&
            TryComp<StorageComponent>(bag, out var storage))
        {
            foreach (var item in storage.Container.ContainedEntities)
            {
                if (MetaData(item).EntityPrototype?.ID != GreetingKey.Id)
                    continue;

                chosen = item;
                break;
            }
        }

        if (!novice && chosen == null)
            return;

        var installed = holder.KeysUnlocked && holder.KeyContainer.Count < holder.KeySlots &&
                        (chosen is { } key
                            ? _containers.Insert(key, holder.KeyContainer)
                            : TrySpawnInContainer(GreetingKey, ears.Value, EncryptionKeyHolderComponent.KeyContainerName, out _));

        if (!installed && chosen == null)
            _inventory.SpawnItemOnEntity(args.Mob, GreetingKey);

        _chat.DispatchServerMessage(args.Player, Loc.GetString(installed ? "pirate-greeting-installed" : "pirate-greeting-spare"));
    }
}
