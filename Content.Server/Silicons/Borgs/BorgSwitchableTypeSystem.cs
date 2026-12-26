// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Silicons.Laws; // Pirate
using Content.Server.Inventory;
using Content.Shared._Pirate.Silicons; // Pirate: Starlight chassis reset
using Content.Shared._CorvaxNext.Silicons.Borgs.Components;
using Content.Shared.Inventory;
using Content.Shared.Mind.Components; // Pirate
using Content.Shared.Radio.Components;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Silicons.Borgs.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Silicons.Borgs;

/// <summary>
/// Server-side logic for borg type switching. Handles more heavyweight and server-specific switching logic.
/// </summary>
public sealed partial class BorgSwitchableTypeSystem : SharedBorgSwitchableTypeSystem // DeltaV: Made partial
{
    [Dependency] private readonly BorgSystem _borgSystem = default!;
    [Dependency] private readonly ServerInventorySystem _inventorySystem = default!;

    protected override void SelectBorgModule(Entity<BorgSwitchableTypeComponent> ent, ProtoId<BorgTypePrototype> borgType, ProtoId<BorgSubtypePrototype> borgSubtype)
    {
        var prototype = Prototypes.Index(borgType);
        var subtypePrototype = Prototypes.Index(borgSubtype); // goob

        // Assign radio channels
        string[] radioChannels = [.. ent.Comp.InherentRadioChannels, .. prototype.RadioChannels];
        if (TryComp(ent, out IntrinsicRadioTransmitterComponent? transmitter))
            transmitter.Channels = [.. radioChannels];

        if (TryComp(ent, out ActiveRadioComponent? activeRadio))
            activeRadio.Channels = [.. radioChannels];

        // Corvax-Next-AiRemoteControl-Start
        if (TryComp(ent, out AiRemoteControllerComponent? aiRemoteComp))
        {
            if (TryComp(aiRemoteComp.AiHolder, out IntrinsicRadioTransmitterComponent? stationAiTransmitter) && transmitter != null)
            {
                aiRemoteComp.PreviouslyTransmitterChannels = [.. radioChannels];
                transmitter.Channels = [.. stationAiTransmitter.Channels];
            }

            if (TryComp(aiRemoteComp.AiHolder, out ActiveRadioComponent? stationAiActiveRadio) && activeRadio != null)
            {
                aiRemoteComp.PreviouslyActiveRadioChannels = [.. radioChannels];
                activeRadio.Channels = [.. stationAiActiveRadio.Channels];
            }
        }
        // Corvax-Next-AiRemoteControl-End

        // Borg transponder for the robotics console
        if (TryComp(ent, out BorgTransponderComponent? transponder))
        {
            _borgSystem.SetTransponderSprite(
                (ent.Owner, transponder),
                // Pirate: use the subtype-specific body state for the transponder.
                new SpriteSpecifier.Rsi(
                    subtypePrototype.SpritePath,
                    subtypePrototype.SpriteBodyState ?? prototype.SpriteBodyState)); // goob - Use the subtype `SpritePath` instead of a hardcoded rsi

            _borgSystem.SetTransponderName(
                (ent.Owner, transponder),
                Loc.GetString($"borg-type-{borgType}-transponder"));
        }

        // Configure modules
        if (TryComp(ent, out BorgChassisComponent? chassis))
        {
            var chassisEnt = (ent.Owner, chassis);
            _borgSystem.SetMaxModules(
                chassisEnt,
                prototype.ExtraModuleCount + prototype.DefaultModules.Length);

            _borgSystem.SetModuleWhitelist(chassisEnt, prototype.ModuleWhitelist);

            foreach (var module in prototype.DefaultModules)
            {
                var moduleEntity = Spawn(module);
                var borgModule = Comp<BorgModuleComponent>(moduleEntity);
                _borgSystem.SetBorgModuleDefault((moduleEntity, borgModule), true);
                _borgSystem.InsertModule(chassisEnt, moduleEntity);
            }
        }

        // Begin DeltaV Code: Custom lawset patching
        // Pirate: resetting hardware must not overwrite the current laws.
        if (prototype.Lawset is { } lawset && !HasComp<BorgChassisResetComponent>(ent) &&
            !(TryComp<MindContainerComponent>(ent, out var occupant) &&
              TryComp<ProgrammedBorgBrainComponent>(occupant.Mind, out var program) && program.Chassis == ent.Owner))
            ConfigureLawset(ent, lawset);
        // End DeltaV Code

        // Pirate: keep the chassis inventory and AI law component when a type redeclares them.
        if (prototype.AddComponents is { } addComponents)
            EntityManager.AddComponents(ent, addComponents, removeExisting: false);

        // Configure inventory template (used for hat spacing)
        if (TryComp(ent, out InventoryComponent? inventory))
        {
            _inventorySystem.SetTemplateId((ent.Owner, inventory), prototype.InventoryTemplateId);
            // Pirate: bugborgs supply hat displacements on the existing inventory.
            if (prototype.AddComponents != null &&
                prototype.AddComponents.TryGetValue("Inventory", out var entry) &&
                entry.Component is InventoryComponent template)
                _inventorySystem.SetDisplacements((ent.Owner, inventory), template.Displacements,
                    template.MaleDisplacements, template.FemaleDisplacements);
        }

        base.SelectBorgModule(ent, borgType, borgSubtype);
    }
}
