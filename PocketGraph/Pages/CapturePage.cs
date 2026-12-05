using PocketGraph.Services;

namespace PocketGraph.Pages;

/// <summary>Quick capture: one thought, its #topics and @people, where you were, and what it follows.</summary>
public sealed class CapturePage : ContentPage
{
    private const string LocationPref = "capture.location";

    private readonly Editor _editor;
    private readonly Label _preview;
    private readonly Switch _locationSwitch;
    private readonly Switch _continueSwitch;
    private readonly Label _continueLabel;
    private readonly Button _captureButton;
    private readonly Label _status;
    private readonly CollectionView _recent;
    private string? _lastIdeaId;
    private bool _dirty = true;

    public CapturePage()
    {
        Title = "Capture";

        _editor = new Editor
        {
            Placeholder = "What's on your mind?  Use #topic and @Person",
            AutoSize = EditorAutoSizeOption.TextChanges,
            MinimumHeightRequest = 110,
            MaximumHeightRequest = 220,
            FontSize = 18,
        };
        _editor.TextChanged += (_, _) => UpdatePreview();

        _preview = new Label { FontSize = 13, TextColor = Colors.Gray, IsVisible = false };

        _locationSwitch = new Switch { IsToggled = Preferences.Default.Get(LocationPref, true) };
        _locationSwitch.Toggled += (_, e) => Preferences.Default.Set(LocationPref, e.Value);

        _continueSwitch = new Switch { IsToggled = false, IsEnabled = false };
        _continueLabel = new Label { Text = "Continue last thought", VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };

        _captureButton = new Button { Text = "Capture", FontAttributes = FontAttributes.Bold, HeightRequest = 52 };
        _captureButton.Clicked += OnCapture;

        _status = new Label { FontSize = 13, IsVisible = false };

        _recent = new CollectionView
        {
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new DataTemplate(BuildRow),
            EmptyView = new Label
            {
                Text = "Nothing captured yet. Write a thought above, or load demo ideas under Insights.",
                TextColor = Colors.Gray, Margin = new Thickness(0, 12), HorizontalTextAlignment = TextAlignment.Center,
            },
        };
        _recent.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is NodeSummary idea)
            {
                _recent.SelectedItem = null;
                await AppServices.ShowInMindMapAsync(idea.Id);
            }
        };

        var options = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) },
            ColumnSpacing = 4,
        };
        options.Add(_locationSwitch, 0);
        options.Add(new Label { Text = "📍 Location   ", VerticalOptions = LayoutOptions.Center }, 1);
        options.Add(_continueSwitch, 2);
        options.Add(_continueLabel, 3);

        var header = new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(12, 12, 12, 4),
            Children =
            {
                _editor,
                _preview,
                options,
                _captureButton,
                _status,
                new Label { Text = "Recent", FontAttributes = FontAttributes.Bold, FontSize = 16, Margin = new Thickness(0, 10, 0, 0) },
            },
        };

        var grid = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        grid.Add(header, 0, 0);
        grid.Add(new ContentView { Content = _recent, Padding = new Thickness(12, 0) }, 0, 1);
        Content = grid;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            AppServices.Store.Changed -= OnStoreChanged;
            AppServices.Store.Changed += OnStoreChanged;
        }
        catch (Exception ex)
        {
            ShowStatus("Could not open your graph: " + AppServices.Describe(ex), error: true);
            _captureButton.IsEnabled = false;
            return;
        }
        if (_dirty) await RefreshAsync();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(async () =>
    {
        if (IsVisible) await RefreshAsync(); else _dirty = true;
    });

    private async Task RefreshAsync()
    {
        _dirty = false;
        try
        {
            _recent.ItemsSource = await AppServices.Store.RecentIdeasAsync(50);
        }
        catch (Exception ex)
        {
            ShowStatus(AppServices.Describe(ex), error: true);
        }
    }

    private void UpdatePreview()
    {
        var parsed = CaptureParser.Parse(_editor.Text ?? "");
        var parts = parsed.Topics.Select(t => "#" + t).Concat(parsed.People.Select(p => "👤 " + p)).ToList();
        _preview.Text = "Links to: " + string.Join("   ", parts);
        _preview.IsVisible = parts.Count > 0;
    }

    private async void OnCapture(object? sender, EventArgs e)
    {
        var text = _editor.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        _captureButton.IsEnabled = false;
        try
        {
            (GeoPoint Point, string? PlaceName)? where = null;
            if (_locationSwitch.IsToggled)
            {
                _captureButton.Text = "Finding location…";
                where = await AppServices.GetLocationAsync();
            }
            _captureButton.Text = "Saving…";

            var id = await AppServices.Store.CaptureAsync(new CaptureInput(
                text,
                where?.Point,
                where?.PlaceName,
                LinkFromIdeaId: _continueSwitch.IsToggled ? _lastIdeaId : null));

            _lastIdeaId = id;
            _continueSwitch.IsEnabled = true;
            _continueLabel.Text = $"Continue: “{Shorten(text, 28)}”";
            _editor.Text = "";

            var parsed = CaptureParser.Parse(text);
            var bits = new List<string>();
            if (parsed.Topics.Count > 0) bits.Add($"{parsed.Topics.Count} topic(s)");
            if (parsed.People.Count > 0) bits.Add($"{parsed.People.Count} person/people");
            if (where is { } w) bits.Add(w.PlaceName ?? "your location");
            else if (_locationSwitch.IsToggled) bits.Add("no location available");
            ShowStatus("Captured" + (bits.Count > 0 ? ", linked to " + string.Join(", ", bits) : "") + ".");
        }
        catch (Exception ex)
        {
            ShowStatus("Capture failed: " + AppServices.Describe(ex), error: true);
        }
        finally
        {
            _captureButton.Text = "Capture";
            _captureButton.IsEnabled = true;
        }
    }

    private void ShowStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.TextColor = error ? Colors.IndianRed : Colors.Gray;
        _status.IsVisible = true;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private static View BuildRow()
    {
        var text = new Label { FontSize = 15, MaxLines = 3, LineBreakMode = LineBreakMode.TailTruncation };
        text.SetBinding(Label.TextProperty, nameof(NodeSummary.Caption));
        var detail = new Label { FontSize = 12, TextColor = Colors.Gray };
        detail.SetBinding(Label.TextProperty, nameof(NodeSummary.Detail));
        return new VerticalStackLayout
        {
            Padding = new Thickness(0, 8),
            Spacing = 2,
            Children = { text, detail, new BoxView { HeightRequest = 1, Color = Color.FromArgb("#33888888"), Margin = new Thickness(0, 6, 0, 0) } },
        };
    }
}
