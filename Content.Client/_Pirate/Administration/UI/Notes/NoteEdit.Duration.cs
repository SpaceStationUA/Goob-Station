// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: relative note durations, based on Starlight #7113.

using Content.Shared.Administration.Notes;

namespace Content.Client.Administration.UI.Notes;

public sealed partial class NoteEdit
{
    // Use the same fixed minute counts as BanPanel. Zero means an exact local date.
    private static readonly (int Minutes, string Label)[] Units =
    [
        (1, "ban-panel-minutes"),
        (60, "ban-panel-hours"),
        (1440, "ban-panel-days"),
        (10080, "ban-panel-weeks"),
        (43200, "ban-panel-months"),
        (525600, "ban-panel-years"),
    ];

    private SharedAdminNote? _original;
    private (string Text, int Minutes) _initialDuration;

    private void InitializeDuration(SharedAdminNote? note)
    {
        _original = note;
        foreach (var (minutes, label) in Units)
            ExpiryUnit.AddItem(Loc.GetString(label), minutes);

        ExpiryUnit.AddItem(Loc.GetString("pirate-admin-note-date"), 0);
        ExpiryUnit.SelectId(1440);
        ExpiryUnit.OnItemSelected += args =>
        {
            ExpiryUnit.SelectId(args.Id);
            ExpiryLineEdit.ModulateSelfOverride = null;
            ExpiryLineEdit.PlaceHolder = args.Id == 0 ? Loc.GetString("admin-note-editor-expiry-placeholder") : "1";
        };
        ExpiryLineEdit.PlaceHolder = "1";
    }

    private void ShowDuration(DateTime created, DateTime expiry)
    {
        // A client and server stamp the dates separately. Keep the exact stored instant on text-only edits.
        var duration = (expiry - created).TotalMinutes;
        var text = expiry.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var minutes = 0;
        for (var i = Units.Length - 1; i >= 0; i--)
        {
            var unit = Units[i].Minutes;
            var amount = Math.Round(duration / unit);
            if (amount < 1 || Math.Abs(duration - amount * unit) > 0.5)
                continue;

            text = amount.ToString();
            minutes = unit;
            break;
        }

        ExpiryLineEdit.Text = text;
        ExpiryUnit.SelectId(minutes);
        _initialDuration = (text, minutes);
    }

    private bool TryGetExpiry(out DateTime expiry)
    {
        var text = ExpiryLineEdit.Text.Trim();
        var unit = ExpiryUnit.SelectedId;
        var now = DateTime.UtcNow;
        if (_original?.ExpiryTime is { } original && (text, unit) == _initialDuration)
        {
            expiry = original;
            return true;
        }

        if (unit == 0)
        {
            if (!DateTime.TryParse(text, out expiry))
                return false;

            expiry = expiry.ToUniversalTime();
            return expiry > now;
        }

        expiry = default;
        if (!int.TryParse(text, out var count) || count <= 0)
            return false;

        var start = _original?.CreatedAt ?? now;
        var minutes = (long) count * unit;
        if (minutes > (DateTime.MaxValue - start).Ticks / TimeSpan.TicksPerMinute)
            return false;

        expiry = DateTime.SpecifyKind(start.AddTicks(minutes * TimeSpan.TicksPerMinute), DateTimeKind.Utc);
        return expiry > now;
    }
}
