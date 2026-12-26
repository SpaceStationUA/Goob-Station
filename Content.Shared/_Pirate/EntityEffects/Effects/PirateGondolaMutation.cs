// SPDX-FileCopyrightText: 2026 Pirate
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.EntityEffects.Effects;

public sealed partial class PirateGondolaMutation : EntityEffectBase<PirateGondolaMutation>
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(120);

    [DataField]
    public TimeSpan GradualDuration = TimeSpan.FromSeconds(10);

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("reagent-effect-guidebook-pirate-gondola-mutation");
}
