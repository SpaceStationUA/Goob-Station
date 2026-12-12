// SPDX-FileCopyrightText: Impstation contributors
// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: AGPL-3.0-only AND MIT

namespace Content.Pirate.Server.CrewMedal;

[RegisterComponent]
public sealed partial class CrewMedalComponent : Component
{
    // An empty inscription is valid. Null means the medal is ordinary starting gear or hasn't been prepared yet.
    public string? Reason;
    public string? Recipient;
}
