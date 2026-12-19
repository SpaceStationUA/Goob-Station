// SPDX-License-Identifier: MIT
// Adapted from Starlight #7042 for Pirate's photo cards.

using Content.Client._Pirate.Photo.UI;
using Content.Shared._Pirate.MassMedia;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.MassMedia;

public sealed class ClientNewsPhotoViewSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    private PhotoCardWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<NewsArticlePhotoDataEvent>(OnPhotoData);
    }

    private void OnPhotoData(NewsArticlePhotoDataEvent ev)
    {
        CloseWindow();
        _window = _ui.CreateWindow<PhotoCardWindow>();
        _window.OnClose += CloseWindow;
        _window.SetMetadata(ev.Title, null);
        _window.ShowImage(ev.Image);
        _window.OpenCentered();
    }

    public override void Shutdown()
    {
        CloseWindow();
        base.Shutdown();
    }

    private void CloseWindow()
    {
        if (_window == null)
            return;

        _window.OnClose -= CloseWindow;
        _window.ClearImage();
        _window.Close();
        _window = null;
    }
}
