// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.MedicalScanner;
using Content.Shared._Pirate.Medical; // Pirate
using Content.Shared._Pirate.Triage.MedicalRecords; // Pirate
using Content.Shared._Shitmed.Targeting; // Shitmed Change
using Content.Shared._Shitmed.Medical.HealthAnalyzer; // Shitmed Change
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client.HealthAnalyzer.UI
{
    [UsedImplicitly]
    public sealed class HealthAnalyzerBoundUserInterface : BoundUserInterface
    {
        [ViewVariables]
        private HealthAnalyzerWindow? _window;

        public HealthAnalyzerBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
        {
        }

        protected override void Open()
        {
            base.Open();

            _window = this.CreateWindow<HealthAnalyzerWindow>();
            _window.OnBodyPartSelected += SendBodyPartMessage; // Shitmed Change
            _window.OnModeChanged += SendModeMessage;
            _window.PrintReport.OnPressed += _ => SendMessage(new HealthAnalyzerPrintReportMessage()); // Pirate
            _window.Triage.OnStatusChanged += status => SendMessage(new HealthAnalyzerTriageStatusMessage(status)); // Pirate
            _window.Triage.OnClaim += () => SendMessage(new HealthAnalyzerTriageClaimMessage()); // Pirate
            _window.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        }


        protected override void ReceiveMessage(BoundUserInterfaceMessage message)
        {
            if (_window == null)
                return;

            switch (message)
            {
                case HealthAnalyzerReportReadyMessage: // Pirate
                    _window.PrintReport.Text = Loc.TryGetString("analyzer-print-last-report", out var label)
                        ? label
                        : Loc.GetString("forensic-scanner-interface-print");
                    _window.PrintReport.Visible = true;
                    break;
                case HealthAnalyzerTriageUpdateMessage triage: // Pirate
                    _window.Triage.Populate(triage);
                    break;
                case HealthAnalyzerBodyMessage bodyMessage:
                    _window.Populate(bodyMessage);
                    break;
                case HealthAnalyzerOrgansMessage organsMessage:
                    _window.Populate(organsMessage);
                    break;
                case HealthAnalyzerChemicalsMessage chemicalsMessage:
                    _window.Populate(chemicalsMessage);
                    break;
            }
        }

        // Shitmed Change Start
        private void SendBodyPartMessage(TargetBodyPart? part, EntityUid target) => SendMessage(new HealthAnalyzerPartMessage(EntMan.GetNetEntity(target), part ?? null));

        private void SendModeMessage(HealthAnalyzerMode mode, EntityUid target) => SendMessage(new HealthAnalyzerModeSelectedMessage(EntMan.GetNetEntity(target), mode));
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
                return;

            if (_window != null)
                _window.OnBodyPartSelected -= SendBodyPartMessage;

            _window?.Dispose();
        }

        // Shitmed Change End
    }
}