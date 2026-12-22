// SPDX-License-Identifier: MIT

using System.Linq;
using System.Numerics;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.Bitrunning;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Computers.QuantumConsole;

public sealed partial class PirateQuantumConsoleWindow : FancyWindow
{
    public event Action<string>? OnSetDomain;
    public event Action? OnStopDomain;

    private int _selectedTab;
    private PirateQuantumConsoleState? _state;

    private readonly Label _starsLabel;
    private readonly BoxContainer _tabBar;
    private readonly BoxContainer _domainList;
    private readonly Label _activeLabel;
    private readonly Label _occupantsLabel;
    private readonly Button _stopButton;
    private readonly List<Button> _tabButtons = new();

    public PirateQuantumConsoleWindow()
    {
        IoCManager.InjectDependencies(this);
        RobustXamlLoader.Load(this);

        Title = "Quantum Console";
        MinSize = new Vector2(520, 420);
        SetSize = new Vector2(560, 620);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(10),
            SeparationOverride = 8,
        };
        ContentsContainer.AddChild(root);

        _starsLabel = new Label { Text = "★ 0" };
        root.AddChild(_starsLabel);

        _tabBar = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 4,
        };
        var tabNames = new[] { "Peaceful", "Easy", "Medium", "Hard" };
        for (var i = 0; i < tabNames.Length; i++)
        {
            var index = i;
            var button = new Button { Text = tabNames[i], MinWidth = 100 };
            button.OnPressed += _ =>
            {
                _selectedTab = index;
                UpdateTabs();
                RebuildDomains();
            };
            _tabButtons.Add(button);
            _tabBar.AddChild(button);
        }
        root.AddChild(_tabBar);

        var scroll = new ScrollContainer { VerticalExpand = true };
        _domainList = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 6,
        };
        scroll.AddChild(_domainList);
        root.AddChild(scroll);

        var status = new PanelContainer { Margin = new Thickness(0, 8, 0, 0) };
        var statusRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            Margin = new Thickness(8, 6),
        };
        _activeLabel = new Label { Text = "Nothing loaded", HorizontalExpand = true };
        _occupantsLabel = new Label { Text = "0 bitrunners" };
        _stopButton = new Button { Text = "Stop Domain", Disabled = true };
        _stopButton.OnPressed += _ => OnStopDomain?.Invoke();
        statusRow.AddChild(_activeLabel);
        statusRow.AddChild(_occupantsLabel);
        statusRow.AddChild(_stopButton);
        status.AddChild(statusRow);
        root.AddChild(status);

        UpdateTabs();
    }

    public void UpdateState(PirateQuantumConsoleState state)
    {
        _state = state;
        _starsLabel.Text = $"★ {state.Stars}";
        RebuildDomains();
        UpdateStatus();
    }

    private void UpdateTabs()
    {
        for (var i = 0; i < _tabButtons.Count; i++)
        {
            _tabButtons[i].Disabled = false;
            if (i == _selectedTab)
                _tabButtons[i].Modulate = Color.White;
            else
                _tabButtons[i].Modulate = Color.Gray;
        }
    }

    private void RebuildDomains()
    {
        _domainList.RemoveAllChildren();
        if (_state == null)
            return;

        var domains = _state.Domains.Where(d => d.Difficulty == _selectedTab).ToList();
        if (domains.Count == 0)
        {
            _domainList.AddChild(new Label { Text = "No domains." });
            return;
        }

        foreach (var domain in domains)
        {
            var unlocked = IsUnlocked(domain);
            _domainList.AddChild(BuildDomainCard(domain, unlocked));
        }
    }

    private static readonly int[] UnlockThresholds = { 0, 1, 5, 10 };

    private bool IsUnlocked(PirateQuantumConsoleDomainState domain)
    {
        var required = domain.Difficulty >= 0 && domain.Difficulty < UnlockThresholds.Length
            ? UnlockThresholds[domain.Difficulty]
            : int.MaxValue;
        return _state != null && _state.Stars >= required;
    }

    private Control BuildDomainCard(PirateQuantumConsoleDomainState domain, bool unlocked)
    {
        var panel = new PanelContainer { Margin = new Thickness(0, 4, 0, 0) };
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(10, 8),
            SeparationOverride = 4,
        };

        var title = new Label
        {
            Text = unlocked ? domain.Name : "???",
            StyleClasses = { StyleClass.LabelHeading },
        };
        body.AddChild(title);

        var desc = new Label
        {
            Text = unlocked ? domain.Desc : "Limited scanning capabilities. Cannot infer domain details.",
            StyleClasses = { StyleClass.LabelWeak },
        };
        body.AddChild(desc);

        body.AddChild(new Label { Text = $"Cost: {domain.Cost}  Reward: {domain.Reward}" });

        var deploy = new Button
        {
            Text = _state != null && _state.ActiveDomain == domain.Id ? "Deployed" : "Deploy",
            Disabled = !unlocked || _state == null || _state.ActiveDomain != null || _state.Stars < domain.Cost,
            Margin = new Thickness(0, 6, 0, 0),
        };
        deploy.OnPressed += _ => OnSetDomain?.Invoke(domain.Id);
        body.AddChild(deploy);

        if (!unlocked)
            panel.Modulate = Color.White.WithAlpha(0.5f);

        panel.AddChild(body);
        return panel;
    }

    private void UpdateStatus()
    {
        if (_state == null)
            return;

        var activeName = "Nothing loaded";
        if (_state.ActiveDomain != null)
        {
            var domain = _state.Domains.FirstOrDefault(d => d.Id == _state.ActiveDomain);
            activeName = domain?.Name ?? _state.ActiveDomain;
        }

        _activeLabel.Text = activeName;
        _occupantsLabel.Text = $"{_state.Occupants} bitrunners";
        _stopButton.Disabled = _state.ActiveDomain == null;
    }
}