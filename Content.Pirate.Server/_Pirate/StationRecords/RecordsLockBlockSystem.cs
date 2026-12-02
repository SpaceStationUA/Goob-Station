// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared._Pirate.StationRecords;
using Content.Server._Pirate.StationRecords;
using Content.Shared._Pirate.CriminalRecords;
using Content.Shared._Pirate.StationRecords;
using Content.Shared.CartridgeLoader;
using Content.Shared.CriminalRecords;
using Content.Shared.Popups;
using Content.Shared.PsionicsRecords;
using Content.Shared.StationRecords;

namespace Content.Pirate.Server._Pirate.StationRecords;

public sealed class RecordsLockBlockSystem : EntitySystem
{
    [Dependency] private readonly RecordsLockSystem _lock = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BoundUserInterfaceMessageAttempt>(OnMessageAttempt);
    }

    private void OnMessageAttempt(ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.Cancelled || !IsRecordChange(args.Message) || !_lock.IsLocked())
            return;

        args.Cancel();
        _popup.PopupEntity(Loc.GetString("records-locked-popup"), args.Actor, args.Actor, PopupType.SmallCaution);
    }

    private static bool IsRecordChange(BoundUserInterfaceMessage message)
    {
        return message switch
        {
            CriminalRecordChangeStatus
                or CriminalRecordAddHistory
                or CriminalRecordDeleteHistory
                or CriminalRecordEditIdentity
                or CriminalRecordEditForensics
                or CriminalRecordCreateRecord
                or CriminalRecordUploadPhoto => true,
            CriminalRecordAddCitation
                or CriminalRecordPayCitation
                or CriminalRecordVoidCitation
                or CitationPaymentMessage => true,
            GeneralRecordCreateRecord
                or GeneralRecordEditIdentity
                or GeneralRecordEditForensics
                or DeleteStationRecord => true,
            PsionicsRecordChangeStatus => true,
            RecordLogAddNoteMessage
                or RecordLogDeleteMessage
                or RecordPortraitUploadMessage => true,
            CartridgeUiMessage { MessageEvent: RecordsCartridgeUiMessageEvent { Message: { } inner } } => IsRecordChange(inner),
            _ => false,
        };
    }
}
