// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Administration.Bwoink;
using Content.Shared.Administration;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace Content.Client.Administration.UI.Bwoink;

public sealed partial class BwoinkPanel
{
    // Keep the normal text styles. Only the dedicated info tag is interactive.
    private static readonly Type[] AHelpTags =
    [
        typeof(BoldItalicTag), typeof(BoldTag), typeof(BulletTag), typeof(ColorTag),
        typeof(HeadingTag), typeof(ItalicTag), typeof(AHelpInfoTag),
    ];

    private readonly List<(FormattedMessage Message, string PlainText)> _messages = new();
    private string _filter = string.Empty;

    internal (bool PlaySound, bool AdminOnly)? DraftOptions { get; private set; }

    internal void SaveDraftOptions((bool PlaySound, bool AdminOnly) options)
    {
        DraftOptions = string.IsNullOrWhiteSpace(SenderLineEdit.Text) ? null : options;
    }

    // HistoryLineEdit appends before the send callback. Do not recall staff-only text into a player reply.
    internal void ForgetPrivateMessage(string text)
    {
        var history = SenderLineEdit.History;
        if (history.Count > 0 && history[^1] == text)
        {
            history.RemoveAt(history.Count - 1);
            SenderLineEdit.HistoryIndex = history.Count;
        }
    }

    public AHelpCategory? LastCategory { get; private set; }
    public AHelpCategory SelectedCategory => (AHelpCategory) CategorySelection.SelectedId;

    public static string CategoryName(AHelpCategory category) => Loc.GetString(category switch
    {
        AHelpCategory.Report => "pirate-ahelp-category-report",
        AHelpCategory.Raid => "pirate-ahelp-category-raid",
        AHelpCategory.Event => "pirate-ahelp-category-event",
        AHelpCategory.Question => "pirate-ahelp-category-question",
        _ => "pirate-ahelp-category-other",
    });

    // MentorHelp shares BwoinkPanel but has separate routing and no categories.
    public void EnableAHelp(bool admin)
    {
        SearchRow.Visible = true;
        SearchLine.OnTextChanged += args => FilterMessages(args.Text);
        ClearSearch.OnPressed += _ => SearchLine.SetText(string.Empty, invokeEvent: true);

        if (admin)
            return;

        CategoryRow.Visible = true;
        foreach (var category in Enum.GetValues<AHelpCategory>())
            CategorySelection.AddItem(CategoryName(category), (int) category);

        CategorySelection.SelectId((int) AHelpCategory.Other);
        CategorySelection.OnItemSelected += args => CategorySelection.SelectId(args.Id);
    }

    private void AppendLine(FormattedMessage message, AHelpCategory? category)
    {
        if (!SearchRow.Visible)
        {
            TextOutput.AddMessage(message);
            return;
        }

        if (category != null)
            LastCategory = category;

        var plainText = message.ToString();
        _messages.Add((message, plainText));
        if (plainText.Contains(_filter, StringComparison.OrdinalIgnoreCase))
            TextOutput.AddMessage(message, AHelpTags);
        UpdateCount();
    }

    private void FilterMessages(string input)
    {
        _filter = input.Trim();
        TextOutput.Clear();
        foreach (var (message, text) in _messages)
        {
            if (text.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                TextOutput.AddMessage(message, AHelpTags);
        }

        UpdateCount();
    }

    private void UpdateCount()
    {
        SearchCount.Text = _filter.Length == 0 ? string.Empty : $"{TextOutput.EntryCount}/{_messages.Count}";
        ClearSearch.Disabled = SearchLine.Text.Length == 0;
    }
}
