// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Shared._Pirate.StationRadio;
using Robust.Server.ServerStatus;

namespace Content.Goobstation.Server.VoiceChat;

public sealed partial class VoiceChatManager
{
    private const string StudioPath = PagePath + "/studio/";
    private readonly ConcurrentDictionary<string, RadioStudioFeed> _studios = new();
    private readonly Dictionary<string, (byte[] Body, string Type)> _studioFiles = new();

    public int StudioPort => _server?.LocalEndpoint.Port ?? 0;

    public RadioStudioFeed? OpenStudio(out RadioStudioLink link)
    {
        StartServer();
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        link = new RadioStudioLink(GetPublicUrl(), GetStatusPort(), ticket);
        if (_server == null)
            return null;

        var feed = new RadioStudioFeed(ticket);
        _studios[ticket] = feed;
        return feed;
    }

    public void CloseStudio(RadioStudioFeed feed)
    {
        feed.Close();
        _studios.TryRemove(feed.Ticket, out _);
        if (!_enabled && _studios.IsEmpty)
            StopServer();
    }

    private RadioStudioFeed? ClaimStudio(string ticket) =>
        _studios.TryGetValue(ticket, out var feed) && feed.TryClaim() ? feed : null;

    private void LoadStudioFiles()
    {
        foreach (var (file, type) in new[]
        {
            ("studio.html", "text/html"),
            ("studio.css", "text/css"),
            ("studio.js", "text/javascript"),
            ("studio-worklet.js", "text/javascript"),
        })
        {
            using var stream = typeof(VoiceChatManager).Assembly.GetManifestResourceStream($"RadioStudio.Web.{file}");
            if (stream == null)
            {
                _sawmill.Error($"Missing embedded radio studio file {file}.");
                continue;
            }

            using var data = new MemoryStream();
            stream.CopyTo(data);
            _studioFiles[file] = (data.ToArray(), type + "; charset=utf-8");
        }
    }

    private async Task<bool> ServeStudioAsync(IStatusHandlerContext context, string file)
    {
        if (file == "")
            file = "studio.html";
        if (!_studioFiles.TryGetValue(file, out var resource))
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return true;
        }

        context.ResponseHeaders["Referrer-Policy"] = "no-referrer";
        context.ResponseHeaders["Cache-Control"] = "no-store";
        context.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
        context.ResponseHeaders["X-Frame-Options"] = "DENY";
        if (file == "studio.html")
        {
            var config = JsonSerializer.Serialize(new { wsUrl = _webSocketUrl, wsPort = _webSocketPort });
            var page = Encoding.UTF8.GetString(resource.Body).Replace("/*STUDIO_CONFIG*/", config);
            await context.RespondAsync(page, HttpStatusCode.OK, resource.Type);
        }
        else
            await context.RespondAsync(resource.Body, HttpStatusCode.OK, resource.Type);

        return true;
    }
}
