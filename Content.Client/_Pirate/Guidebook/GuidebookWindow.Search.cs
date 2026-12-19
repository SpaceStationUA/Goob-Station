// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: guide navigation inspired by AdventureTimeSS14 and Starlight #6822.

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Content.Shared.Guidebook;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.ContentPack;
using Robust.Shared.Localization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Guidebook.Controls;

public sealed partial class GuidebookWindow
{
    [Dependency] private readonly ILocalizationManager _localization = default!;
    private static readonly ResPath BookmarksFile = new("/pirate_guide_bookmarks.txt");
    private static readonly Regex Markup = new("<!--.*?-->|<[^>]+>|\\[textlink=\"([^\"]*)\"[^\\]]*\\]|\\[[^\\]]*\\]", RegexOptions.Singleline);
    private readonly Dictionary<ResPath, string> _articleText = new();
    private readonly Dictionary<string, string?> _aliases = new();
    private readonly HashSet<string> _bookmarks = new();
    private readonly List<(GuideEntry Entry, int Rank)> _matches = new();
    private GuideEntry? _homeGuide;
    private GuideEntry? _currentGuide;
    private string[] _terms = [];
    private float _searchDelay;
    private int _nextArticle = -1;

    private void InitializeGuideSearch()
    {
        HomeButton.OnPressed += _ =>
        {
            if (_homeGuide != null)
                ShowGuide(_homeGuide);
        };
        GuideQuery.OnTextChanged += _ => StartGuideSearch();
        OnlyBookmarks.OnToggled += _ => StartGuideSearch();
        GuideResults.OnItemSelected += args =>
        {
            if (GuideResults[args.ItemIndex].Metadata is GuideEntry entry)
                HandleClick(entry.Id);
        };
        ToggleBookmark.OnPressed += _ => ChangeBookmark();
    }

    private void ResetGuideSearch()
    {
        _homeGuide = null;
        OnlyBookmarks.Pressed = false;
        GuideQuery.Text = string.Empty;
        StartGuideSearch();

        _bookmarks.Clear();
        try
        {
            if (!_resourceManager.UserData.Exists(BookmarksFile))
                return;

            using var reader = _resourceManager.UserData.OpenText(BookmarksFile);
            while (reader.ReadLine() is { } id)
                _bookmarks.Add(id);
        }
        catch (IOException error)
        {
            _sawmill.Warning($"Could not load guidebook bookmarks: {error.Message}");
        }
    }

    private void UpdateBookmarkButton(GuideEntry? entry)
    {
        _currentGuide = entry;
        ToggleBookmark.Disabled = entry == null || !Tree.TryGetIndexFromMetadata(entry, out _);
        ToggleBookmark.Text = Loc.GetString(entry != null && _bookmarks.Contains(entry.Id)
            ? "pirate-guide-unsave"
            : "pirate-guide-save");
    }

    private void ChangeBookmark()
    {
        if (_currentGuide is not { } entry)
            return;

        if (!_bookmarks.Remove(entry.Id))
            _bookmarks.Add(entry.Id);

        try
        {
            _resourceManager.UserData.WriteAllText(BookmarksFile, string.Join("\n", _bookmarks));
        }
        catch (IOException error)
        {
            _sawmill.Warning($"Could not save guidebook bookmarks: {error.Message}");
        }

        UpdateBookmarkButton(entry);
        if (OnlyBookmarks.Pressed)
            StartGuideSearch();
    }

    private void StartGuideSearch()
    {
        _matches.Clear();
        GuideResults.Clear();
        _terms = GuideQuery.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var active = _terms.Length != 0 || OnlyBookmarks.Pressed;
        Tree.Visible = !active;
        GuideResults.Visible = active;
        _nextArticle = active ? 0 : -1;
        _searchDelay = _terms.Length == 0 ? 0f : 0.18f;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_nextArticle < 0 || (_searchDelay -= args.DeltaSeconds) > 0)
            return;

        // Search only reachable pages. Bound the number of new resource reads per frame.
        var remainingReads = 8;
        var remainingPages = 64;
        while (_nextArticle < Tree.Items.Count && remainingReads > 0 && remainingPages-- > 0)
        {
            var item = Tree.Items[_nextArticle++];
            if (item.Metadata is not GuideEntry entry || OnlyBookmarks.Pressed && !_bookmarks.Contains(entry.Id))
                continue;

            var title = item.Label.Text ?? string.Empty;
            if (_terms.Length == 0 || _terms.All(term => title.Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                _matches.Add((entry, 0));
                continue;
            }

            if (!_articleText.TryGetValue(entry.Text, out var text))
            {
                remainingReads--;
                text = string.Empty;
                if (_resourceManager.TryContentFileRead(entry.Text, out var stream))
                {
                    using var file = new StreamReader(stream, EncodingHelpers.UTF8);
                    text = Markup.Replace(file.ReadToEnd(), " $1 ");
                }
                _articleText.Add(entry.Text, text);
            }

            if (!_aliases.TryGetValue(entry.Id, out var aliases))
            {
                _localization.TryGetString("pirate-guide-alias-" + entry.Id.ToLowerInvariant(), out aliases);
                _aliases.Add(entry.Id, aliases);
            }
            if (_terms.All(term => title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                   aliases?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ||
                                   text.Contains(term, StringComparison.OrdinalIgnoreCase)))
                _matches.Add((entry, 1));
        }

        if (_nextArticle < Tree.Items.Count)
            return;

        _nextArticle = -1;
        // ItemList recalculates the height of every row on each Add call.
        GuideResults.Add(_matches.OrderBy(m => m.Rank).Select(match => new ItemList.Item(GuideResults)
        {
            Text = Loc.GetString(match.Entry.Name),
            Metadata = match.Entry,
        }));
        if (_matches.Count == 0)
            GuideResults.AddItem(Loc.GetString("pirate-guide-empty"), selectable: false);
    }
}
