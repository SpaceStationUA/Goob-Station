// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Pirate.Client._Pirate.WebUI;
using Content.Pirate.UIKit;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;

namespace Content.IntegrationTests.Tests._Pirate.WebUI;

[TestFixture]
public sealed class NativeWebPanelTest
{
    [Test]
    public async Task ReopeningAndScalingReuseTheNativePanels()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            using var themes = new PanelContainer();
            using var board = new BoxContainer();
            board.AddChild(new Button()); // The board's back button shares the host container.

            PdaThemeHost.Toggle(themes, default);
            EvidenceBoardHost.Toggle(board, default);
            var picker = themes.Children.OfType<UnavailableWebViewControl>().Single();
            var evidence = board.Children.OfType<UnavailableWebViewControl>().Single();
            Assert.That(picker.AlwaysActive, Is.False);
            Assert.That(evidence.AlwaysActive, Is.False);

            var scale = client.CfgMan.GetCVar(CVars.DisplayUIScale);
            try
            {
                client.CfgMan.SetCVar(CVars.DisplayUIScale, scale == 1f ? 1.25f : 1f);
                client.System<PirateThemeClientSystem>().FrameUpdate(0f);
                client.System<PirateEvidenceBoardClientSystem>().FrameUpdate(0f);
            }
            finally
            {
                client.CfgMan.SetCVar(CVars.DisplayUIScale, scale);
            }

            PdaThemeHost.Toggle(themes, default);
            EvidenceBoardHost.Toggle(board, default);
            Assert.That(themes.Children.Single(), Is.SameAs(picker));
            Assert.That(board.Children.OfType<UnavailableWebViewControl>().Single(), Is.SameAs(evidence));
            Assert.That(themes.Visible && picker.Visible, Is.True);
            Assert.That(board.Visible && evidence.Visible, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
