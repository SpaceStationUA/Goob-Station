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
                { "offset", string.Format(CultureInfo.InvariantCulture, "{0:0.###},{1:0.###}", entry.Offset.X, entry.Offset.Y) },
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
            Find(root, "entries") is not YamlSequenceNode parts || parts.Children.Count is 0 or > MaxEntries)
            throw new InvalidDataException();

        var plan = new ConstructionPlan();
        if (Find(root, "note") is { } note)
            plan.Note = Scalar(note);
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

    // The client supports the enumerable mapping interface. Each record has just three fields.
    private static YamlNode? Find(IEnumerable<KeyValuePair<YamlNode, YamlNode>> map, string key)
    {
        foreach (var pair in map)
        {
            if (pair.Key is YamlScalarNode field && field.Value == key)
                return pair.Value;
        }
        return null;
    }

    private static string Field(YamlMappingNode map, string key) => Scalar(Find(map, key));

    private static string Scalar(YamlNode? node) =>
        node is YamlScalarNode { Value: { } text } ? text : throw new InvalidDataException();

    private static bool ParseAxis(string value, out float axis) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out axis) &&
        float.IsFinite(axis) && Math.Abs(axis) <= 256;
}
