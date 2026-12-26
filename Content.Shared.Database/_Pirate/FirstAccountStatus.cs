// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared.Database;

public enum FirstAccountStatus : short
{
    Present = 1,
    Missing = 2,
    Invalid = 3,
    ReadError = 4,
    Timeout = 5,
}
