// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client._Pirate.Chat;
using Content.Shared._Pirate.CCVars;

namespace Content.Client.Options.UI.Tabs;

public sealed partial class CustomizationTab
{
    private void InitializeChatHudOptions()
    {
        Control.AddOptionCheckBox(PirateVars.ChatDraft, ChatDraft);
        Control.AddOptionCheckBox(PirateVars.AnnouncementHud, AnnouncementHud);
        Control.AddOptionPercentSlider(PirateVars.AnnouncementHudX, AnnouncementX);
        Control.AddOptionPercentSlider(PirateVars.AnnouncementHudY, AnnouncementY);
        Control.AddOptionSlider(PirateVars.AnnouncementHudSize, AnnouncementSize, ChatHudPanel.MinFontSize, ChatHudPanel.MaxFontSize);
        Control.AddOptionColorSlider(PirateVars.AnnouncementHudColor, AnnouncementColor);

        AnnouncementPreview.Moved += position =>
        {
            AnnouncementX.Slider.Value = position.X;
            AnnouncementY.Slider.Value = position.Y;
        };
        AnnouncementX.Slider.OnValueChanged += _ => UpdateAnnouncementPosition();
        AnnouncementY.Slider.OnValueChanged += _ => UpdateAnnouncementPosition();
        AnnouncementSize.Slider.OnValueChanged += _ => UpdateAnnouncementPreview();
        AnnouncementColor.Slider.OnColorChanged += _ => UpdateAnnouncementPreview();
        UpdateAnnouncementPosition();
        UpdateAnnouncementPreview();
    }

    private void UpdateAnnouncementPosition()
    {
        AnnouncementPreview.SetAnchor(new Vector2(AnnouncementX.Slider.Value, AnnouncementY.Slider.Value));
    }

    private void UpdateAnnouncementPreview()
    {
        AnnouncementPreview.ShowAnnouncement(Loc.GetString("pirate-chat-announcement-example"),
            (int) AnnouncementSize.Slider.Value, AnnouncementColor.Slider.Color);
    }
}
