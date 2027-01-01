using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.MentorHelp;

[Serializable, NetSerializable]
public sealed class MentorAccessEvent(bool canMentor, bool canModerate, bool canProject) : EntityEventArgs
{
    public readonly bool CanMentor = canMentor;
    public readonly bool CanModerate = canModerate;
    public readonly bool CanProject = canProject; // Pirate: existing staff may answer without projecting.
}

[Serializable, NetSerializable]
public sealed class MentorTicketUpdatedEvent(MentorTicketState ticket) : EntityEventArgs
{
    public readonly MentorTicketState Ticket = ticket;
}

[Serializable, NetSerializable]
public sealed class MentorTicketMessageEvent(int ticket, MentorTicketMessage message) : EntityEventArgs
{
    public readonly int Ticket = ticket;
    public readonly MentorTicketMessage Message = message;
}

[Serializable, NetSerializable]
public sealed class MentorTicketRemovedEvent(int ticket) : EntityEventArgs
{
    public readonly int Ticket = ticket;
}

[Serializable, NetSerializable]
public sealed class MentorTicketSendRequest(int? ticket, string text, bool playSound = true, bool responderOnly = false) : EntityEventArgs
{
    public readonly int? Ticket = ticket;
    public readonly string Text = text;
    public readonly bool PlaySound = playSound; // Pirate
    public readonly bool ResponderOnly = responderOnly; // Pirate
}

[Serializable, NetSerializable]
public sealed class MentorTicketActionRequest(int ticket, MentorTicketAction action) : EntityEventArgs
{
    public readonly int Ticket = ticket;
    public readonly MentorTicketAction Action = action;
}

public sealed partial class MentorHighlightActionEvent : EntityTargetActionEvent;

public sealed partial class MentorReturnActionEvent : InstantActionEvent;
