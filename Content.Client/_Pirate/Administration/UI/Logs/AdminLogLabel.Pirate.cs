// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on Starlight #6048 (Mackamuir, MIT).

using System.Text.RegularExpressions;
using Content.Client.Verbs.UI;
using Content.Shared.Database;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Utility;

namespace Content.Client.Administration.UI.CustomControls;

public sealed partial class AdminLogLabel
{
    // EntityStringRepresentation formats live references as (uid/nNetId, prototype, session).
    private static readonly Regex Reference = new(@"\([0-9]+/n([0-9]+)(?:,[^()\r\n]*)?\)D?");
    private static readonly Color Timestamp = Color.FromHex("#7A7F92");
    private static readonly Color Extreme = Color.FromHex("#E88F8F");
    private static readonly Color High = Color.FromHex("#E8B87F");
    private static readonly Color Low = Color.FromHex("#8F94A3");
    private static readonly Color Normal = Color.FromHex("#C8C8C8");

    private List<(NetEntity Entity, string Label)>? _targets;
    private Popup? _choices;

    private void FormatLog(bool currentRound)
    {
        var text = Log.Message;
        var line = new FormattedMessage();
        line.PushColor(Timestamp);
        line.AddText($"{Log.Date:HH:mm:ss}: ");
        line.Pop();

        // Treat all text, including chat and player names, as literal. Never parse user markup.
        var start = 0;
        if (text.Contains("/n", StringComparison.Ordinal))
        {
            for (var match = Reference.Match(text); match.Success; match = match.NextMatch())
            {
                if (!int.TryParse(match.Groups[1].Value, out var id))
                    continue;

                var target = new NetEntity(id);
                if (!target.IsValid() || target.IsClientSide())
                    continue;

                var reference = match.Value;
                line.AddText(text[start..match.Index]);
                line.PushColor(Color.LightSkyBlue);
                line.AddText(reference);
                line.Pop();
                start = match.Index + match.Length;

                if (!currentRound || reference.EndsWith('D'))
                    continue;

                _targets ??= new();
                if (!_targets.Exists(item => item.Entity == target))
                    _targets.Add((target, reference));
            }
        }

        line.AddText(text[start..]);
        SetMessage(line, Log.Impact switch
        {
            LogImpact.Extreme => Extreme,
            LogImpact.High => High,
            LogImpact.Low => Low,
            _ => Normal,
        });

        if (_targets == null)
            return;

        ToolTip = Loc.GetString("pirate-admin-log-actions");
        MouseFilter = MouseFilterMode.Pass;
        OnKeyBindDown += OnLogPressed;
    }

    private void OnLogPressed(GUIBoundKeyEventArgs args)
    {
        if (args.Function != EngineKeyFunctions.UIRightClick || _targets == null)
            return;

        args.Handle();
        if (_targets.Count == 1)
        {
            OpenTarget(_targets[0].Entity);
            return;
        }

        _choices?.Close();
        var entities = IoCManager.Resolve<IEntityManager>();
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        foreach (var (target, label) in _targets)
        {
            var button = new Button
            {
                Text = entities.TryGetEntity(target, out var uid) && entities.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    ? $"{meta.EntityName} {label}"
                    : label,
            };
            button.OnPressed += _ => OpenTarget(target);
            list.AddChild(button);
        }

        _choices = new Popup();
        var scroll = new ScrollContainer { MaxHeight = 360, MaxWidth = 540, ReturnMeasure = true };
        scroll.AddChild(list);
        _choices.AddChild(scroll);
        _choices.OpenAtMouse();
    }

    private void OpenTarget(NetEntity target)
    {
        _choices?.Close();
        // The server can also resolve entities outside the admin's current PVS.
        UserInterfaceManager.GetUIController<VerbMenuUIController>().OpenVerbMenu(target, true);
    }

    protected override void ExitedTree()
    {
        _choices?.Close();
        _choices = null;
        base.ExitedTree();
    }
}
