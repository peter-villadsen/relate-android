using PocketGraph.Services;

namespace PocketGraph.Pages;

/// <summary>What the graph knows: connections, hubs, loose ends, and getting data in and out.</summary>
public sealed class InsightsPage : ContentPage
{
    private readonly Label _stats;
    private readonly Picker _fromPicker;
    private readonly Picker _toPicker;
    private readonly VerticalStackLayout _hubs;
    private readonly VerticalStackLayout _orphans;
    private readonly VerticalStackLayout _neverActed;
    private readonly Label _status;
    private IReadOnlyList<NodeSummary> _ideas = [];
    private bool _dirty = true;

    public InsightsPage()
    {
        Title = "Insights";

        _stats = new Label { FontSize = 14 };
        _fromPicker = new Picker { Title = "From idea…", ItemDisplayBinding = new Binding(nameof(NodeSummary.Caption)) };
        _toPicker = new Picker { Title = "To idea…", ItemDisplayBinding = new Binding(nameof(NodeSummary.Caption)) };
        var connect = new Button { Text = "Find the connection" };
        connect.Clicked += async (_, _) =>
        {
            if (_fromPicker.SelectedItem is NodeSummary a && _toPicker.SelectedItem is NodeSummary b && a.Id != b.Id)
            {
                await AppServices.ShowPathAsync(a.Id, b.Id);
            }
            else
            {
                ShowStatus("Pick two different ideas.");
            }
        };

        _hubs = new VerticalStackLayout { Spacing = 2 };
        _orphans = new VerticalStackLayout { Spacing = 2 };
        _neverActed = new VerticalStackLayout { Spacing = 2 };
        _status = new Label { FontSize = 13, TextColor = Colors.Gray, IsVisible = false };

        var export = new Button { Text = "Export to Neo4j (Cypher script)" };
        export.Clicked += async (_, _) => await ExportAsync();
        var demo = new Button { Text = "Load demo ideas" };
        demo.Clicked += async (_, _) => await LoadDemoAsync();
        var wipe = new Button { Text = "Delete everything", BackgroundColor = Colors.IndianRed, TextColor = Colors.White };
        wipe.Clicked += async (_, _) => await WipeAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 12,
                Spacing = 8,
                Children =
                {
                    _stats,
                    Heading("How are these connected?"),
                    _fromPicker, _toPicker, connect,
                    Heading("Hubs"),
                    Note("What your thinking keeps coming back to."),
                    _hubs,
                    Heading("Loose ends"),
                    Note("Ideas with no topics, people or links. Worth a look in the weekly review."),
                    _orphans,
                    Heading("Never acted on"),
                    Note("Ideas you keep connecting to that never became a task. ☑ makes one."),
                    _neverActed,
                    Heading("Your data"),
                    Note("Everything stays on this device. Export writes a Cypher script that recreates the graph in Neo4j."),
                    export, demo, wipe, _status,
                },
            },
        };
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
            ShowStatus("Could not open your graph: " + AppServices.Describe(ex));
            return;
        }
        if (_dirty) await RefreshAsync();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => _dirty = true;

    private async Task RefreshAsync()
    {
        _dirty = false;
        try
        {
            var store = AppServices.Store;
            var s = await store.StatsAsync();
            _stats.Text = $"💡 {s.Ideas} ideas   # {s.Topics} topics   👤 {s.People} people   📍 {s.Places} places   🔗 {s.Links} links   ☑ {s.Tasks} tasks";

            var fromId = (_fromPicker.SelectedItem as NodeSummary)?.Id;
            var toId = (_toPicker.SelectedItem as NodeSummary)?.Id;
            _ideas = await store.RecentIdeasAsync(500);
            _fromPicker.ItemsSource = _ideas.ToList();
            _toPicker.ItemsSource = _ideas.ToList();
            _fromPicker.SelectedItem = _ideas.FirstOrDefault(i => i.Id == fromId);
            _toPicker.SelectedItem = _ideas.FirstOrDefault(i => i.Id == toId);

            Fill(_hubs, await store.HubsAsync(8), "No connections yet.");
            Fill(_orphans, await store.OrphansAsync(), "None. Everything is connected.");
            Fill(_neverActed, await store.NeverActedOnAsync(), "Every connected idea has a task.", makeTask: true);
        }
        catch (Exception ex)
        {
            ShowStatus(AppServices.Describe(ex));
        }
    }

    private static void Fill(VerticalStackLayout list, IReadOnlyList<NodeSummary> items, string empty, bool makeTask = false)
    {
        list.Children.Clear();
        if (items.Count == 0)
        {
            list.Children.Add(Note(empty));
            return;
        }
        foreach (var item in items)
        {
            var row = new VerticalStackLayout
            {
                Padding = new Thickness(0, 6),
                Children =
                {
                    new Label { Text = $"{item.Glyph}  {item.Caption}", FontSize = 14, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label { Text = item.Detail, FontSize = 11, TextColor = Colors.Gray },
                },
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await AppServices.ShowInMindMapAsync(item.Id);
            row.GestureRecognizers.Add(tap);
            if (!makeTask)
            {
                list.Children.Add(row);
                continue;
            }
            var grid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
            grid.Add(row, 0);
            var task = new Button { Text = "☑", WidthRequest = 44, HeightRequest = 36, Padding = 0, VerticalOptions = LayoutOptions.Center };
            task.Clicked += async (_, _) =>
            {
                var id = await AppServices.Store.AddTaskAsync(item.Caption, fromIdeaId: item.Id);
                await AppServices.ShowTaskAsync(id);
            };
            grid.Add(task, 1);
            list.Children.Add(grid);
        }
    }

    private async Task ExportAsync()
    {
        try
        {
            var script = await CypherExporter.ExportAsync(AppServices.Store);
            var file = Path.Combine(FileSystem.CacheDirectory, $"pocket-graph-{DateTime.Now:yyyyMMdd-HHmm}.cypher");
            await File.WriteAllTextAsync(file, script);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Pocket Graph export (Cypher)",
                File = new ShareFile(file, "text/plain"),
            });
            ShowStatus($"Exported {script.Count(c => c == '\n')} lines to {file}");
        }
        catch (Exception ex)
        {
            ShowStatus("Export failed: " + AppServices.Describe(ex));
        }
    }

    private async Task LoadDemoAsync()
    {
        try
        {
            var stats = await AppServices.Store.StatsAsync();
            if (stats.Ideas > 0 &&
                !await DisplayAlertAsync("Load demo ideas", $"You already have {stats.Ideas} ideas. Add the demo ideas as well?", "Add", "Cancel"))
            {
                return;
            }
            var n = await DemoData.LoadAsync(AppServices.Store);
            var tasks = stats.Tasks == 0 ? await DemoData.LoadTasksAsync(AppServices.Store) : 0;
            ShowStatus($"Loaded {n} demo ideas" + (tasks > 0 ? $" and {tasks} demo tasks." : "."));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ShowStatus("Loading the demo failed: " + AppServices.Describe(ex));
        }
    }

    private async Task WipeAsync()
    {
        if (!await DisplayAlertAsync("Delete everything", "Delete every idea, task, topic, person, place and link? This can't be undone.", "Delete", "Cancel"))
        {
            return;
        }
        try
        {
            await AppServices.Store.DeleteAllAsync();
            ShowStatus("Deleted everything.");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ShowStatus("Delete failed: " + AppServices.Describe(ex));
        }
    }

    private void ShowStatus(string text)
    {
        _status.Text = text;
        _status.IsVisible = true;
    }

    private static Label Heading(string text) =>
        new() { Text = text, FontSize = 17, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 14, 0, 0) };

    private static Label Note(string text) => new() { Text = text, FontSize = 12, TextColor = Colors.Gray };
}
