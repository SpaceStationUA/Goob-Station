// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;
using System.Text.RegularExpressions;
using Content.Server._Pirate.Administration.Components;
using Content.Shared.Ghost;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Systems;

public sealed partial class BwoinkSystem
{
    // Inspired by WizDen #44319 and #44373. Only search bodies that have had an owner.
    // Match whole words in any case, then narrow ambiguous names with the following words.
    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}_]+")]
    private static partial Regex NameWord();

    private readonly record struct Candidate(NetEntity Body, NetUserId Owner, HashSet<string> Words);

    private IEnumerable<(NetEntity Body, NetUserId Owner, string Name)> PlayerBodies()
    {
        var query = EntityQueryEnumerator<LastBodyOwnerComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var owner, out var meta))
        {
            if (!HasComp<GhostComponent>(uid))
                yield return (GetNetEntity(uid), owner.UserId, meta.EntityName);
        }
    }

    internal static string? LinkBodyNames(string text, IEnumerable<(NetEntity Body, NetUserId Owner, string Name)> bodies)
    {
        const int minWordLength = 4;
        const int maxCandidates = 30;
        if (text.Length is < minWordLength or > MessageLengthCap)
            return null;

        var words = NameWord().Matches(text);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match word in words)
        {
            if (word.Length >= minWordLength)
                wanted.Add(word.Value);
        }

        if (wanted.Count == 0)
            return null;

        var matches = new Dictionary<string, List<Candidate>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (body, owner, name) in bodies)
        {
            HashSet<string>? parts = null;
            foreach (var match in NameWord().EnumerateMatches(name))
            {
                if (match.Length < minWordLength)
                    continue;

                var word = name.Substring(match.Index, match.Length);
                if (!wanted.Contains(word))
                    continue;

                if (!matches.TryGetValue(word, out var candidates))
                    matches[word] = candidates = new List<Candidate>();

                if (candidates.Count >= maxCandidates || candidates.Count > 0 && candidates[^1].Body == body)
                    continue;

                if (parts == null)
                {
                    parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (Match token in NameWord().Matches(name))
                        parts.Add(token.Value);
                }

                candidates.Add(new Candidate(body, owner, parts));
            }
        }

        if (matches.Count == 0)
            return null;

        var output = new StringBuilder();
        var offset = 0;
        var remaining = maxCandidates;
        for (var i = 0; i < words.Count && remaining > 0; i++)
        {
            if (!matches.TryGetValue(words[i].Value, out var candidates))
                continue;

            var start = words[i].Index;
            while (i + 1 < words.Count)
            {
                var next = words[i + 1].Value;
                var refined = candidates.FindAll(candidate => candidate.Words.Contains(next));
                if (refined.Count == 0)
                    break;

                candidates = refined;
                i++;
            }

            var end = words[i].Index + words[i].Length;
            output.Append(FormattedMessage.EscapeText(text[offset..start]));
            output.Append("[bold]").Append(FormattedMessage.EscapeText(text[start..end])).Append("[/bold]");
            output.Append("[ahelpinfo=\"");
            for (var j = 0; j < candidates.Count && remaining > 0; j++, remaining--)
            {
                if (j != 0)
                    output.Append(',');
                output.Append(candidates[j].Body).Append(':').Append(candidates[j].Owner);
            }

            output.Append("\"/]");
            offset = end;
        }

        return output.Append(FormattedMessage.EscapeText(text[offset..])).ToString();
    }
}
