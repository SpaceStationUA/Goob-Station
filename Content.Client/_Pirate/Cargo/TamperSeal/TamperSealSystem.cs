// SPDX-License-Identifier: MIT
// Starlight fbb8161b, cargo seals (198f0bca38).
using Content.Shared._Pirate.Cargo.TamperSeal;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;

namespace Content.Client._Pirate.Cargo.TamperSeal;

/// <inheritdoc/>
public sealed class TamperSealSystem : SharedTamperSealSystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TamperSealComponent, AfterAutoHandleStateEvent>(OnAfterHandleState);
    }

    /// <summary>
    /// Trigger a visuals update on state change. This makes VV writes trigger a visuals update.
    /// </summary>
    private void OnAfterHandleState(EntityUid uid, TamperSealComponent seal, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<AppearanceComponent>(uid, out var appearance))
            Appearance.QueueUpdate(uid, appearance);
    }
}
