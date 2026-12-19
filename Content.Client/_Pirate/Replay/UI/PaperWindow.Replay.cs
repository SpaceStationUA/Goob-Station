// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Paint;
using Content.Shared._Pirate.Paper;
using Content.Shared.Paper;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Paper.UI;

// The observer has no server-side BUI. Keep leaf turns local and leave all edit callbacks disconnected.
public sealed partial class PaperWindow
{
    private EntityUid _replayPaper;
    private List<PaperPage>? _replayPages;
    private PaintImage? _replayPageDrawing;
    private int _recordedPage;
    private string? _replayContent;
    private List<StampDisplayInfo>? _replayStamps;

    internal void OpenReplayPaper(EntityUid target, PaperComponent paper)
    {
        _replayPaper = target;
        MaxInputLength = paper.ContentSize;
        if (_entityManager.TryGetComponent<PaperVisualsComponent>(target, out var visuals))
            InitVisuals(target, visuals);

        OnPageAction += (action, index, _, _) =>
        {
            if (action == PaperComponent.PaperPageAction.Turn)
                ShowReplayPage(index);
        };

        RefreshReplayPaper(paper);
        OpenCenteredLeft();
    }

    internal void RefreshReplayPaper(PaperComponent paper)
    {
        var recordedPage = _entityManager.TryGetComponent<DiaryCoverComponent>(_replayPaper, out var cover)
            ? cover.CurrentPage
            : 0;
        if (recordedPage == _recordedPage && paper.Content == _replayContent && paper.StampedBy == _replayStamps)
            return;

        var first = _replayContent == null;
        _recordedPage = recordedPage;
        _replayContent = paper.Content;
        _replayStamps = paper.StampedBy;
        if (cover != null || _entityManager.HasComponent<PaperPagesComponent>(_replayPaper))
        {
            // The networked content contains the entire encoded diary. The client's page component
            // only has prototype defaults and must never be used to retrieve the recorded text.
            _replayPages = PaperPageFormat.Decode(PaperPageFormat.StripLegacyCoverMeta(paper.Content));
            ShowReplayPage(first ? recordedPage : CurrentPage);
            return;
        }

        Populate(new PaperComponent.PaperBoundUserInterfaceState(paper.Content, paper.StampedBy));
        DisableReplayFormButtons();
    }

    private void ShowReplayPage(int index)
    {
        if (_replayPages is not { Count: > 0 } pages)
            return;

        index = Math.Clamp(index, 0, pages.Count - 1);
        var page = pages[index];
        // Only the leaf open in the recording receives paint deltas. Other leaves use saved images.
        _paperEntity = index == _recordedPage ? _replayPaper : null;
        _replayPageDrawing = _paperEntity == null &&
            _entityManager.TryGetComponent<PaintSurfaceComponent>(_replayPaper, out var surface)
            ? PaintImageCodec.Decode(page.Drawing, surface.Size)
            : null;

        Populate(new PaperComponent.PaperBoundUserInterfaceState(page.Content, page.Signatures,
            currentPage: index, pageCount: pages.Count));
        DisableReplayFormButtons();
    }

    private void DisableReplayFormButtons()
    {
        foreach (var child in WrittenTextLabel.Children)
        {
            if (child is BaseButton button)
                button.Disabled = true;
        }
    }
}
