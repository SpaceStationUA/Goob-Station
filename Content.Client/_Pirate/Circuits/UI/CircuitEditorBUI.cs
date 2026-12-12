// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using Content.Pirate.Shared.Circuits;
using Robust.Client.UserInterface;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Utility;
using YamlDotNet.RepresentationModel;

namespace Content.Client._Pirate.Circuits.UI;

public sealed partial class CircuitEditorBUI : BoundUserInterface
{
    [Dependency] private readonly IFileDialogManager _dialog = default!;
    [Dependency] private readonly ILogManager _log = default!;
    [Dependency] private readonly ISerializationManager _serMan = default!;

    private readonly ISawmill _sawmill;
    private CircuitEditorWindow? _window;
    private CircuitData? _data;
    private uint _revision;

    public CircuitEditorBUI(EntityUid owner, Enum key) : base(owner, key)
    {
        _sawmill = _log.GetSawmill("circuits");
    }

    protected override void Open()
    {
        if (IsOpened)
            return;

        base.Open();

        _window = this.CreateWindow<CircuitEditorWindow>();
        _window.OnClear += () => SendEdit(new CircuitEditorClearMessage());
        _window.OnImport += ImportCircuit;
        _window.OnExport += ExportCircuit;
        _window.OnAddGate += gate => SendEdit(new CircuitEditorAddGateMessage(gate));
        _window.OnMoveGate += (index, pos) => SendEdit(new CircuitEditorMoveGateMessage(index, pos));
        _window.OnRemoveGate += index => SendEdit(new CircuitEditorRemoveGateMessage(index));
        _window.OnLinkGate += (input, index, n) => SendEdit(new CircuitEditorLinkMessage(input, index, n));
        _window.OnUnlinkGate += (index, n) => SendEdit(new CircuitEditorUnlinkMessage(index, n));

        // Keep the request after the input that opens the UI in the same tick.
        if (PlayerManager.LocalEntity is { } actor && UiSystem.IsUiOpen(Owner, UiKey, actor))
            SendPredictedMessage(new CircuitEditorRequestMessage());
    }

    private void SendEdit(CircuitEditMessage message)
    {
        if (_data == null)
            return;

        message.Revision = _revision;
        SendMessage(message);
    }

    private async void ImportCircuit()
    {
        var editing = _data;
        try
        {
            var filters = new FileDialogFilters(new FileDialogFilters.Group("yml"));
            if (await _dialog.OpenFile(filters, FileAccess.Read) is not { } file)
                return;

            using var reader = new StreamReader(file, EncodingHelpers.UTF8);
            if (file.Length > 512 * 1024)
                throw new InvalidDataException();

            var yamlStream = new YamlStream();
            yamlStream.Load(reader);
            if (yamlStream.Documents.Count != 1 ||
                yamlStream.Documents[0].RootNode is not YamlMappingNode root)
                throw new InvalidDataException();

            CheckTree(root, new HashSet<YamlNode>(ReferenceEqualityComparer.Instance), 0);
            var mapping = root.ToDataNodeCast<MappingDataNode>();
            if (!mapping.ContainsKey("gates") && !mapping.ContainsKey("outputIndices"))
                throw new InvalidDataException();

            var data = _serMan.Read<CircuitData>(mapping, notNullableOverride: true);
            if (!data.Validate())
                throw new InvalidDataException();
            if (!IsOpened || editing == null || !ReferenceEquals(editing, _data))
                return;
            SendEdit(new CircuitEditorImportMessage(data));
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Invalid circuit file: {e.Message}");
            _window?.ShowError("circuit-editor-invalid");
        }
    }

    // A blueprint is a small tree. Reject recursive aliases and deep input
    // before converting YAML nodes into the engine's serialization model.
    private static void CheckTree(YamlNode node, HashSet<YamlNode> visited, int depth)
    {
        if (depth > 10 || !visited.Add(node))
            throw new InvalidDataException();

        if (node is YamlMappingNode map)
        {
            foreach (var (key, value) in map)
            {
                if (key is not YamlScalarNode)
                    throw new InvalidDataException();
                CheckTree(value, visited, depth + 1);
            }
        }
        else if (node is YamlSequenceNode sequence)
        {
            if (sequence.Children.Count > CircuitComponent.MaxGates)
                throw new InvalidDataException();
            foreach (var child in sequence.Children)
                CheckTree(child, visited, depth + 1);
        }
    }

    private async void ExportCircuit()
    {
        if (_data is not { } data)
            return;

        try
        {
            var node = _serMan.WriteValue(data.GetType(), data);
            var filters = new FileDialogFilters(new FileDialogFilters.Group("yml"));
            if (await _dialog.SaveFile(filters) is not { } file)
                return;

            using var writer = new StreamWriter(file.fileStream);
            node.Write(writer);
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Unable to save circuit: {e.Message}");
            _window?.ShowError("circuit-editor-save-error");
        }
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not CircuitEditorState state)
            return;

        _data = state.Data;
        _revision = state.Revision;
        _window?.UpdateState(state);
    }
}
