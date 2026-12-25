// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Omu #1309 (Cosmatic Drift) and Starlight #4938.

using Content.Shared.Actions;
using Content.Shared.Alert;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Administration.Ghost;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AdminGhostComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool BlockInteraction;

    [DataField]
    public ProtoId<AlertPrototype> InteractionAlert = "ToggleInteraction";

    [DataField]
    public EntProtoId HideAction = "ActionToggleAGhostHide";

    [ViewVariables] public EntityUid? HideActionEntity;
    [ViewVariables] public bool Hidden;
}

public sealed partial class ToggleInteractionEvent : BaseAlertEvent;
public sealed partial class ToggleAGhostHideEvent : InstantActionEvent;
