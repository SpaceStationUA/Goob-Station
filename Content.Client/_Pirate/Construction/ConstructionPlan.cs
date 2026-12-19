// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: local construction plans inspired by Starlight #5649.

using System.Globalization;
using System.IO;
using System.Numerics;
using YamlDotNet.RepresentationModel;

namespace Content.Client.Construction;

internal sealed class ConstructionPlan
{
    public const int MaxEntries = 128;
    public const int MaxBytes = 128 * 1024;
    public const int MaxNote = 160;
    public readonly List<Part> Entries = new();
    public string Note = string.Empty;

    internal readonly record struct Part(string Recipe, Vector2 Offset, Direction Direction);

    // Persist only relative geometry and recipe IDs. Never deserialize user-supplied component data.
    public void Write(TextWriter writer)
    {
        var parts = new YamlSequenceNode();
        foreach (var entry in Entries)
        {
            parts.Add(new YamlMappingNode
            {
                { "recipe", entry.Recipe },
                { "offset", FormattableString.Invariant($"{entry.Offset.X:0.###},{entry.Offset.Y:0.###}") },
                { "direction", entry.Direction.ToString() },
            });
        }

        var root = new YamlMappingNode
        {
            { "version", "1" },
            { "note", new YamlScalarNode(Note) { Style = YamlDotNet.Core.ScalarStyle.DoubleQuoted } },
            { "entries", parts },
        };
        new YamlStream(new YamlDocument(root)).Save(writer, false);
    }

    public static ConstructionPlan Read(TextReader reader)
    {
        var yaml = new YamlStream();
        yaml.Load(reader);
        if (yaml.Documents.Count != 1 ||
            yaml.Documents[0].RootNode is not YamlMappingNode root ||
            Field(root, "version") != "1" ||
            !root.Children.TryGetValue("entries", out var node) ||
            node is not YamlSequenceNode parts || parts.Children.Count is 0 or > MaxEntries)
            throw new InvalidDataException();

        var plan = new ConstructionPlan();
        if (root.Children.ContainsKey("note"))
            plan.Note = Field(root, "note");
        if (plan.Note.Length > MaxNote || plan.Note.Contains('\n') || plan.Note.Contains('\r'))
            throw new InvalidDataException();

        foreach (var element in parts.Children)
        {
            if (element is not YamlMappingNode part)
                throw new InvalidDataException();

            var recipe = Field(part, "recipe");
            var offset = Field(part, "offset").Split(',');
            if (string.IsNullOrWhiteSpace(recipe) || recipe.Length > 128 || offset.Length != 2 ||
                !ParseAxis(offset[0], out var x) || !ParseAxis(offset[1], out var y) ||
                !Enum.TryParse<Direction>(Field(part, "direction"), out var dir) ||
                dir is not (Direction.South or Direction.East or Direction.North or Direction.West))
                throw new InvalidDataException();

            plan.Entries.Add(new Part(recipe, new Vector2(x, y), dir));
        }

        return plan;
    }

    private static string Field(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var raw) && raw is YamlScalarNode { Value: { } text }
            ? text
            : throw new InvalidDataException();

    private static bool ParseAxis(string value, out float axis) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out axis) &&
        float.IsFinite(axis) && Math.Abs(axis) <= 256;
}
