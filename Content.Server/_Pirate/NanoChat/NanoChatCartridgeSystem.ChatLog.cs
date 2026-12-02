using System.Linq;
using Content.Shared._DV.CartridgeLoader.Cartridges;
using Content.Shared._DV.NanoChat;
using Content.Shared.Access.Components;
using Robust.Shared.Player;

namespace Content.Server._DV.CartridgeLoader.Cartridges;

public sealed partial class NanoChatCartridgeSystem
{
    private const string PdaChatSawmillName = "con";

    [Dependency] private readonly ILogManager _logManager = default!;

    private ISawmill? _pdaChatSawmill;

    private void LogPdaChatMessage(EntityUid actor,
        Entity<NanoChatCardComponent> sender,
        uint recipientNumber,
        List<Entity<NanoChatCardComponent>> recipients,
        string? rawContent,
        string? photoFileName,
        bool deliveryFailed)
    {
        _pdaChatSawmill ??= _logManager.GetSawmill(PdaChatSawmillName);

        var player = TryComp<ActorComponent>(actor, out var actorComp)
            ? actorComp.PlayerSession.Name
            : Name(actor);

        var senderName = GetPdaChatCardName(sender) ?? Name(actor);
        var recipientName = GetPdaChatRecipientName(sender, recipientNumber, recipients);

        var text = rawContent?.Trim() ?? string.Empty;
        if (text.Length > NanoChatMessage.MaxContentLength)
            text = text[..NanoChatMessage.MaxContentLength];

        var photo = string.IsNullOrWhiteSpace(photoFileName) ? string.Empty : $" [PHOTO: {photoFileName}]";
        var failed = deliveryFailed ? " [DELIVERY FAILED]" : string.Empty;

        var entry = $"{player}:pda {senderName} -> {recipientName}: \"{text}\"{photo}{failed}";
        _pdaChatSawmill.Info(entry.ReplaceLineEndings("\\n"));
    }

    private string? GetPdaChatCardName(EntityUid card)
    {
        return TryComp<IdCardComponent>(card, out var idCard) && !string.IsNullOrWhiteSpace(idCard.FullName)
            ? idCard.FullName
            : null;
    }

    private string GetPdaChatRecipientName(Entity<NanoChatCardComponent> sender,
        uint recipientNumber,
        List<Entity<NanoChatCardComponent>> recipients)
    {
        var names = recipients
            .Select(recipient => GetPdaChatCardName(recipient))
            .Where(name => name != null)
            .Distinct()
            .ToList();

        if (names.Count > 0)
            return string.Join(", ", names);

        if (_nanoChat.GetRecipient((sender, sender.Comp), recipientNumber) is { } contact &&
            !string.IsNullOrWhiteSpace(contact.Name))
        {
            return contact.Name;
        }

        return GetCardInfo(recipientNumber)?.Name ?? $"#{recipientNumber:D4}";
    }
}
