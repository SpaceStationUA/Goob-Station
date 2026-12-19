// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from new-frontiers-14/frontier-station-14 b846abd5, public contracts.
using Content.Client.UserInterface.Fragments;
using Content.Shared._Pirate.CartridgeLoader;
using Content.Shared.CartridgeLoader;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.CartridgeLoader;

public sealed partial class PublicJobsUi : UIFragment
{
    private BoxContainer _root = default!;
    private BoxContainer _jobs = default!;
    private Button _notifications = default!;
    private Button _publish = default!;
    private LineEdit _title = default!;
    private LineEdit _description = default!;
    private LineEdit _reward = default!;
    private OptionButton _category = default!;
    private BoundUserInterface _ui = default!;
    private bool _online;

    public override Control GetUIFragmentRoot() => _root;

    public override void Setup(BoundUserInterface userInterface, EntityUid? fragmentOwner)
    {
        _ui = userInterface;
        _root = Column();
        var controls = new BoxContainer();
        _root.AddChild(controls);
        var refresh = new Button { Text = Loc.GetString("pirate-jobs-refresh") };
        refresh.OnPressed += _ => Send(new(PublicJobsAction.Refresh));
        controls.AddChild(refresh);
        _notifications = new Button { HorizontalExpand = true };
        _notifications.OnPressed += _ => Send(new(PublicJobsAction.Notifications));
        controls.AddChild(_notifications);
        _jobs = Column();
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        scroll.AddChild(_jobs);
        _root.AddChild(scroll);

        var form = new BoxContainer();
        _category = new OptionButton { HorizontalExpand = true };
        foreach (var category in Enum.GetValues<PublicJobCategory>())
            _category.AddItem(Category(category), (int) category);
        _category.OnItemSelected += args => _category.SelectId(args.Id);
        _category.SelectId(0);
        form.AddChild(_category);
        _reward = new LineEdit
        {
            PlaceHolder = Loc.GetString("pirate-jobs-reward"),
            IsValid = text => text.Length == 0 || int.TryParse(text, out var n) && n is >= 0 and <= PublicJobsMessage.MaxReward,
            HorizontalExpand = true,
        };
        form.AddChild(_reward);
        _root.AddChild(form);

        _title = new LineEdit { PlaceHolder = Loc.GetString("pirate-jobs-title"), IsValid = text => text.Length <= PublicJobsMessage.MaxNameLength };
        _description = new LineEdit { PlaceHolder = Loc.GetString("pirate-jobs-details"), IsValid = text => text.Length <= PublicJobsMessage.MaxDescriptionLength };
        _root.AddChild(_title);
        _root.AddChild(_description);
        _publish = new Button { Text = Loc.GetString("pirate-jobs-publish"), Disabled = true };
        _root.AddChild(_publish);
        _publish.OnPressed += _ =>
        {
            if (int.TryParse(_reward.Text, out var reward))
                Send(new(PublicJobsAction.Publish, category: (PublicJobCategory) _category.SelectedId,
                    title: _title.Text, description: _description.Text, reward: reward));
        };
        _title.OnTextChanged += _ => UpdatePublish();
        _description.OnTextChanged += _ => UpdatePublish();
        _reward.OnTextChanged += _ => UpdatePublish();
        _root.AddChild(TextBlock(Loc.GetString("pirate-jobs-payment")));
    }

    private void Send(PublicJobsMessage message) => _ui.SendMessage(new CartridgeUiMessage(message));

    private void UpdatePublish()
        => _publish.Disabled = !_online || string.IsNullOrWhiteSpace(_title.Text) ||
                               string.IsNullOrWhiteSpace(_description.Text) ||
                               !int.TryParse(_reward.Text, out var reward) || reward <= 0;

    private static string Category(PublicJobCategory category)
        => Loc.GetString($"pirate-jobs-category-{(int) category}");

    private static BoxContainer Column()
        => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true, SeparationOverride = 4 };

    private static RichTextLabel TextBlock(string text)
    {
        var label = new RichTextLabel { HorizontalExpand = true };
        var message = new FormattedMessage();
        message.AddText(text);
        label.SetMessage(message);
        return label;
    }

    public override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not PublicJobsUiState board)
            return;

        _online = board.Online;
        UpdatePublish();
        _notifications.Text = Loc.GetString(board.Notify ? "pirate-jobs-mute" : "pirate-jobs-notify");
        _jobs.RemoveAllChildren();
        if (board.Jobs.Count == 0)
            _jobs.AddChild(TextBlock(Loc.GetString(board.Online ? "pirate-jobs-empty" : "pirate-jobs-offline")));

        foreach (var job in board.Jobs)
        {
            var row = Column();
            var header = new BoxContainer();
            header.AddChild(new Label
            {
                HorizontalExpand = true,
                Text = Loc.GetString("pirate-jobs-heading", ("category", Category(job.Category)), ("reward", job.Reward)),
            });
            if (board.Removable.Contains(job.Id))
            {
                var remove = new Button { Text = Loc.GetString("pirate-jobs-remove") };
                remove.OnPressed += _ => Send(new(PublicJobsAction.Remove, job.Id));
                header.AddChild(remove);
            }

            row.AddChild(header);
            row.AddChild(TextBlock($"{job.Title} — {job.Author}"));
            row.AddChild(TextBlock(job.Description));
            var panel = new PanelContainer();
            panel.AddStyleClass("InsetPanel");
            panel.AddChild(row);
            _jobs.AddChild(panel);
        }
    }
}
