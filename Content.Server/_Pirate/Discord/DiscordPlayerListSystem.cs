// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Discord;
using Content.Shared._Pirate.CCVars;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Discord;

public sealed class DiscordPlayerListSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly DiscordWebhook _discord = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    private readonly CancellationTokenSource _shutdown = new();
    private Task _worker = Task.CompletedTask;
    private string _url = string.Empty;
    private WebhookIdentifier? _webhook;
    private ulong _messageId;
    private (ResPath Path, ulong Id)? _pendingSave;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_config, PirateVars.DiscordPlayersWebhook, OnWebhookChanged, true);
    }

    public override void Shutdown()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
        base.Shutdown();
    }

    private void OnWebhookChanged(string url)
    {
        _url = url;
        _webhook = null;
        if (!string.IsNullOrWhiteSpace(url) && _worker.IsCompleted)
            _worker = RunAsync(_shutdown.Token);
    }

    private async Task RunAsync(CancellationToken cancel)
    {
        // Real time keeps the list current even when the empty server pauses simulation.
        while (!cancel.IsCancellationRequested && !string.IsNullOrWhiteSpace(_url))
        {
            try
            {
                await PublishAsync(_url, cancel);
            }
            catch (Exception e)
            {
                Log.Warning($"Could not update Discord player list: {e.GetType().Name}");
            }

            if (_pendingSave is { } pending)
                TrySaveMessageId(pending.Path, pending.Id);

            await Task.Delay(TimeSpan.FromMinutes(1), cancel);
        }
    }

    private static ResPath MessagePath(WebhookIdentifier webhook) => new($"/discord-players-{ulong.Parse(webhook.Id)}.txt");

    private ulong LoadMessageId(ResPath path)
    {
        if (_pendingSave is { } pending && pending.Path == path)
            return pending.Id;

        if (!_resources.UserData.TryReadAllText(path, out var text))
            return 0;

        if (ulong.TryParse(text, out var id) && id != 0)
            return id;

        Log.Warning($"Invalid Discord player list ID in {path}, creating a replacement.");
        return 0;
    }

    private void TrySaveMessageId(ResPath path, ulong id)
    {
        try
        {
            var data = _resources.UserData;
            if (data.RootDir is { } root)
            {
                // The provider's Rename cannot replace a previous ID.
                var file = Path.Combine(root, path.Filename);
                File.WriteAllText(file + ".tmp", id.ToString());
                File.Move(file + ".tmp", file, overwrite: true);
            }
            else
                data.WriteAllText(path, id.ToString());

            _pendingSave = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Could not save Discord player list ID ({e.GetType().Name}), retrying next update.");
        }
    }

    private async Task PublishAsync(string url, CancellationToken cancel)
    {
        if (_webhook is not { } webhook)
        {
            if (await _discord.GetWebhook(url) is not { } data || url != _url || cancel.IsCancellationRequested)
                return;

            webhook = data.ToIdentifier();
            _messageId = LoadMessageId(MessagePath(webhook));
            _webhook = webhook;
        }

        var now = DateTimeOffset.UtcNow;
        var sessions = _players.Sessions;
        var players = new List<(string, short, TimeSpan)>(sessions.Length);
        foreach (var session in sessions)
        {
            if (session.ConnectedTime == default || session.Channel is not { IsConnected: true })
                continue;

            players.Add((session.Name, session.Ping, now.UtcDateTime - session.ConnectedTime));
        }

        var payload = FormatList(players, now);

        if (_messageId != 0)
        {
            using var edit = await _discord.EditMessage(webhook, _messageId, payload);
            if (edit.StatusCode != HttpStatusCode.NotFound || !IsUnknownMessage(await edit.Content.ReadAsStringAsync(cancel)))
                return;
        }

        if (cancel.IsCancellationRequested || url != _url)
            return;

        using var created = await _discord.CreateMessage(webhook, payload);
        if (!created.IsSuccessStatusCode)
            return;

        using var message = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        _messageId = ulong.Parse(message.RootElement.GetProperty("id").GetString()!);
        _pendingSave = (MessagePath(webhook), _messageId);
    }

    // A missing webhook is also a 404. Only replace a confirmed deleted message.
    internal static bool IsUnknownMessage(string error)
    {
        using var json = JsonDocument.Parse(error);
        return json.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 10008;
    }

    internal static WebhookPayload FormatList(List<(string Name, short Ping, TimeSpan Duration)> players, DateTimeOffset now)
    {
        const int descriptionLimit = 4096;
        var text = new StringBuilder(Math.Min(descriptionLimit, 96 + players.Count * 33));
        text.Append($"Оновлено <t:{now.ToUnixTimeSeconds()}:R>\n");
        if (players.Count == 0)
        {
            text.Append("На сервері поки нікого немає.");
        }
        else
        {
            players.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            text.Append("```\n");
            text.Append($"{"Нікнейм",-16} {"Пінг",8} {"У грі",6}\n");
            for (var i = 0; i < players.Count; i++)
            {
                var (name, ping, duration) = players[i];
                name = name.Replace('`', '\'').ReplaceLineEndings(" ");
                var minutes = Math.Max(0, (int) duration.TotalMinutes);
                var start = text.Length;
                text.Append($"{name,-16} {ping,5} мс {minutes / 60,3}:{minutes % 60:00}\n");
                // Leave room for the final count and closing code fence on oversized servers.
                if (text.Length + 32 <= descriptionLimit)
                    continue;

                text.Length = start;
                text.Append($"… ще гравців: {players.Count - i}\n");
                break;
            }
            text.Append("```");
        }

        return new WebhookPayload
        {
            Embeds =
            [
                new WebhookEmbed
                {
                    Title = $"👥  Зараз на сервері • {players.Count}",
                    Color = players.Count == 0 ? 0x8795A1 : 0x2ECC97,
                    Description = text.ToString(),
                },
            ],
        };
    }
}
