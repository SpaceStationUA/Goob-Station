// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared._Pirate.Screens;

namespace Content.Client.Communications.UI;

public sealed partial class CommunicationsConsoleMenu
{
    internal void SetupDisplays(Action<BoundUserInterfaceMessage> send)
    {
        if (!_entManager.TryGetComponent<StatusDisplayControllerComponent>(Console, out var controller))
        {
            BroadcastButton.Visible = false;
            return;
        }

        DisplaysButton.Visible = true;
        foreach (var mode in Enum.GetValues<StatusDisplayContent>())
            DisplayMode.AddItem(Loc.GetString($"status-display-content-{mode}"), (int) mode);

        DisplaysButton.OnPressed += _ =>
        {
            DisplayPanel.Visible = !DisplayPanel.Visible;
            if (!DisplayPanel.Visible)
                return;

            var settings = controller.Settings;
            DisplayMode.SelectId((int) settings.Content);
            DisplayBorder.Pressed = settings.ShowAlertBorder;
            DisplayLine1.Text = settings.Line1;
            DisplayLine2.Text = settings.Line2;
        };
        DisplayMode.OnItemSelected += args => DisplayMode.SelectId(args.Id);
        DisplayApply.OnPressed += _ =>
        {
            var settings = new DisplaySettings((StatusDisplayContent) DisplayMode.SelectedId,
                DisplayBorder.Pressed, DisplayLine1.Text, DisplayLine2.Text);
            send(new StatusDisplayConfigurationMessage(settings));
        };
    }
}
