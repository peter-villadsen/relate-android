using PocketGraph.Controls;
using PocketGraph.Graph;
using PocketGraph.Services;

namespace PocketGraph.Pages;

/// <summary>
/// The mind map: any node at the centre, its neighbourhood in rings around it. Tap to select,
/// tap again to re-centre, link two nodes, and follow suggestions the graph makes.
/// Navigated to with <c>?centre=id</c>, or <c>?from=id&amp;to=id</c> to show how two nodes connect.
/// </summary>
public sealed class MindMapPage : ContentPage, IQueryAttributable
{
    private readonly SearchBar _search;
    private readonly CollectionView _results;
    private readonly Picker _hopsPicker;
    private readonly GraphCanvas _canvas;
    private readonly Label _banner;
    private readonly Label _cardTitle;
    private readonly Label _cardDetail;
    private readonly HorizontalStackLayout _cardButtons;
    private readonly VerticalStackLayout _suggestions;
    private readonly ActivityIndicator _busy;

    private string? _centreId;            // stable app id of the centre node
    private (string From, string To)? _path;
    private VisualNode? _selected;
    private VisualNode? _linkSource;      // link mode: the next tapped node is linked to this one
    private bool _dirty = true;

    public MindMapPage()
    {
        Title = "Mind map";

        _search = new SearchBar { Placeholder = "Find an idea, #topic, person or place" };
        _search.TextChanged += async (_, e) => await SearchAsync(e.NewTextValue);
        _results = new CollectionView
        {
            IsVisible = false,
            MaximumHeightRequest = 260,
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new DataTemplate(() =>
            {
                var l = new Label { Padding = new Thickness(12, 10), LineBreakMode = LineBreakMode.TailTruncation };
                l.SetBinding(Label.TextProperty, new MultiBinding
                {
                    StringFormat = "{0}  {1}",
                    Bindings = { new Binding(nameof(NodeSummary.Glyph)), new Binding(nameof(NodeSummary.Caption)) },
                });
                return l;
            }),
        };
        _results.SetAppThemeColor(BackgroundColorProperty, Colors.White, Color.FromArgb("#2A2A2A"));
        _results.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not NodeSummary hit) return;
            _results.SelectedItem = null;
            _search.Text = "";
            _search.Unfocus();
            _path = null;
            _centreId = hit.Id;
            await LoadAsync();
        };

        _hopsPicker = new Picker
        {
            ItemsSource = new[] { "1 hop", "2 hops", "3 hops" },
            SelectedIndex = Preferences.Default.Get("mindmap.hops", 2) - 1,
            WidthRequest = 100,
        };
        _hopsPicker.SelectedIndexChanged += async (_, _) =>
        {
            Preferences.Default.Set("mindmap.hops", Hops);
            if (_path is null) await LoadAsync();
        };

        _canvas = new GraphCanvas();
        _canvas.Drawable.CaptionsBelow = true;
        _canvas.Drawable.ShowLegend = true;
        _canvas.ItemTapped += OnItemTapped;

        _banner = new Label
        {
            IsVisible = false,
            Padding = new Thickness(10, 6),
            BackgroundColor = Color.FromArgb("#FF9800"),
            TextColor = Colors.Black,
            FontAttributes = FontAttributes.Bold,
        };
        _banner.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(CancelLinkMode) });

        _busy = new ActivityIndicator { IsRunning = false, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

        _cardTitle = new Label { FontSize = 16, FontAttributes = FontAttributes.Bold, MaxLines = 3, LineBreakMode = LineBreakMode.TailTruncation };
        _cardDetail = new Label { FontSize = 12, TextColor = Colors.Gray };
        _cardButtons = new HorizontalStackLayout { Spacing = 6 };
        _suggestions = new VerticalStackLayout { Spacing = 2 };

        var card = new Border
        {
            Padding = 10,
            StrokeThickness = 1,
            Content = new ScrollView
            {
                Content = new VerticalStackLayout { Spacing = 6, Children = { _cardTitle, _cardDetail, _cardButtons, _suggestions } },
            },
            MaximumHeightRequest = 210,
        };

        card.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb("#DDD"), Color.FromArgb("#444"));

        var top = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        top.Add(_search, 0);
        top.Add(_hopsPicker, 1);

        var canvasArea = new Grid { Children = { _canvas, _busy } };
        var stack = new Grid
        {
            Padding = 8,
            RowSpacing = 6,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
        };
        stack.Add(top, 0, 0);
        stack.Add(_banner, 0, 1);
        stack.Add(canvasArea, 0, 2);
        stack.Add(card, 0, 3);
        stack.Add(_results, 0, 1);         // search results overlay the banner and the map
        Grid.SetRowSpan(_results, 2);
        _results.VerticalOptions = LayoutOptions.Start;
        _results.ZIndex = 10;
        Content = stack;
    }

    private int Hops => Math.Max(0, _hopsPicker.SelectedIndex) + 1;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("from", out var from) && query.TryGetValue("to", out var to))
        {
            _path = (Uri.UnescapeDataString((string)from), Uri.UnescapeDataString((string)to));
            _centreId = _path.Value.From;
        }
        else if (query.TryGetValue("centre", out var centre))
        {
            _path = null;
            _centreId = Uri.UnescapeDataString((string)centre);
        }
        _dirty = true;
        query.Clear();   // so the same navigation can happen twice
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
            ShowMessage("Could not open your graph", AppServices.Describe(ex));
            return;
        }
        if (_dirty) await LoadAsync();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => _dirty = true;

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync()
    {
        _dirty = false;
        _selected = null;
        CancelLinkMode();
        _busy.IsRunning = true;
        try
        {
            var store = AppServices.Store;
            if (_centreId is null)
            {
                _centreId = (await store.RecentIdeasAsync(1)).FirstOrDefault()?.Id;
                if (_centreId is null)
                {
                    _canvas.Show(null);
                    ShowMessage("Nothing here yet", "Capture a thought, or load the demo ideas under Insights.");
                    return;
                }
            }

            GraphView? view;
            if (_path is { } p)
            {
                view = await store.PathAsync(p.From, p.To);
                if (view is null)
                {
                    // Not connected: show the start, and say so.
                    _path = null;
                    view = await store.NeighbourhoodAsync(p.From, Hops);
                    await LayoutAndShowAsync(view);
                    ShowMessage("Not connected", "These two ideas don't connect, not even through topics, people or places. Link them?",
                        ("🔗 Link them", async () => { await store.LinkAsync(p.From, p.To); _path = p; await LoadAsync(); }));
                    return;
                }
                await LayoutAndShowAsync(view, forceDirected: true);
                var steps = view.Highlighted.Count / 2;
                ShowMessage($"Connected in {steps} step{(steps == 1 ? "" : "s")}",
                    "The highlighted chain is the shortest path through your ideas, topics, people and places.",
                    ("◎ Back to mind map", async () => { _path = null; await LoadAsync(); }));
                return;
            }

            view = await store.NeighbourhoodAsync(_centreId, Hops);
            if (view is null)
            {
                _centreId = null;   // deleted meanwhile: fall back to the latest idea
                await LoadAsync();
                return;
            }
            await LayoutAndShowAsync(view);
            await ShowCardAsync(_canvas.Graph?.Nodes.FirstOrDefault(n => n.ElementId == view.CentreElementId));
        }
        catch (Exception ex)
        {
            ShowMessage("Something went wrong", AppServices.Describe(ex));
        }
        finally
        {
            _busy.IsRunning = false;
        }
    }

    private async Task LayoutAndShowAsync(GraphView? view, bool forceDirected = false)
    {
        if (view is null) { _canvas.Show(null); return; }
        await Task.Run(() =>
        {
            if (forceDirected || view.CentreElementId is null) ForceDirectedLayout.Run(view.Graph);
            else RadialLayout.Run(view.Graph, view.CentreElementId);
        });
        _canvas.Show(view.Graph, view.CentreElementId, view.Highlighted);
    }

    // ------------------------------------------------------------------ interaction

    private async void OnItemTapped(object? sender, object? item)
    {
        if (item is not VisualNode node)
        {
            // In link mode, only a node (or the banner's Cancel) ends it.
            if (_linkSource is null && _path is null) await ShowCardAsync(CentreNode);
            return;
        }

        if (_linkSource is { } source)
        {
            CancelLinkMode();
            if (source.AppId is { } a && node.AppId is { } b && a != b)
            {
                await AppServices.Store.LinkAsync(a, b);
                await LoadAsync();
            }
            return;
        }

        if (ReferenceEquals(node, _selected) && node.AppId is { } id && _path is null)
        {
            _centreId = id;             // second tap: re-centre
            await LoadAsync();
            return;
        }

        _selected = node;
        await ShowCardAsync(node);
    }

    private VisualNode? CentreNode =>
        _canvas.Graph?.Nodes.FirstOrDefault(n => n.ElementId == _canvas.Drawable.CentreElementId);

    private async Task ShowCardAsync(VisualNode? node)
    {
        _suggestions.Children.Clear();
        _cardButtons.Children.Clear();
        if (node is null) return;

        var label = node.Labels.Count > 0 ? node.Labels[0] : "Node";
        var summary = new NodeSummary(node.AppId ?? node.ElementId, label, "", null);
        _cardTitle.Text = $"{summary.Glyph}  {FullText(node)}";
        bool isCentre = node.ElementId == _canvas.Drawable.CentreElementId;
        _cardDetail.Text = $"{label} · {Plural(node.Degree, "connection")}" +
                           (isCentre ? "" : " · tap again to centre");

        if (!isCentre)
        {
            AddButton("◎ Centre", async () => { _centreId = node.AppId; await LoadAsync(); });
        }
        AddButton("🔗 Link…", () => StartLinkMode(node));
        if (label == "Task" && node.AppId is { } taskId)
        {
            AddButton("☑ Tasks", () => AppServices.ShowTaskAsync(taskId));
        }
        else if (label == "Idea" && node.AppId is { } ideaId)
        {
            AddButton("☑ Task", async () =>
            {
                var id = await AppServices.Store.AddTaskAsync(FullText(node), fromIdeaId: ideaId);
                await AppServices.ShowTaskAsync(id);
            });
        }
        AddButton("🗑", async () => await DeleteAsync(node));

        if (label is "Person" or "Topic" && node.AppId is { } focusId)
        {
            var open = (await AppServices.Store.FocusOptionsAsync()).FirstOrDefault(o => o.Node.Id == focusId);
            if (open is not null) AddButton($"⏳ Waiting on ({open.OpenTasks})", () => AppServices.ShowWaitingOnAsync(focusId));
        }

        if (label != "Idea" || node.AppId is null) return;

        if (await AppServices.Store.IdeaProgressAsync(node.AppId) is { } progress)
        {
            _suggestions.Children.Add(new Label { Text = "☑ " + progress.Summary, FontAttributes = FontAttributes.Bold, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) });
            foreach (var task in progress.Tasks)
            {
                var row = new Label
                {
                    Text = $"{task.State switch { TaskState.Done => "✓", TaskState.Ready => "▶", _ => "⏳" }}  {task.Title}",
                    FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, Padding = new Thickness(0, 4),
                    TextDecorations = task.Done ? TextDecorations.Strikethrough : TextDecorations.None,
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += async (_, _) => await AppServices.ShowTaskAsync(task.Id);
                row.GestureRecognizers.Add(tap);
                _suggestions.Children.Add(row);
            }
        }
        var suggestions = await AppServices.Store.SuggestAsync(node.AppId, limit: 3);
        if (suggestions.Count == 0) return;

        _suggestions.Children.Add(new Label { Text = "Related, not linked yet", FontAttributes = FontAttributes.Bold, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) });
        foreach (var s in suggestions)
        {
            var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
            var text = new VerticalStackLayout
            {
                Children =
                {
                    new Label { Text = "💡 " + s.Idea.Caption, FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label { Text = s.ViaText, FontSize = 11, TextColor = Colors.Gray },
                },
            };
            row.Add(text, 0);
            var link = new Button { Text = "＋", WidthRequest = 44, HeightRequest = 36, Padding = 0 };
            link.Clicked += async (_, _) =>
            {
                await AppServices.Store.LinkAsync(node.AppId, s.Idea.Id);
                await LoadAsync();
            };
            row.Add(link, 1);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => { _centreId = s.Idea.Id; await LoadAsync(); };
            text.GestureRecognizers.Add(tap);
            _suggestions.Children.Add(row);
        }
    }

    private static string Plural(long n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    private static string FullText(VisualNode node) =>
        node.Properties.GetValueOrDefault("text") as string
        ?? node.Properties.GetValueOrDefault("title") as string
        ?? (node.Labels.Contains("Topic") ? "#" : "") + (node.Properties.GetValueOrDefault("name") as string ?? node.Caption);

    private void StartLinkMode(VisualNode source)
    {
        _linkSource = source;
        _banner.Text = $"Tap the node to link “{source.Caption}” to.   ✕ Cancel";
        _banner.IsVisible = true;
    }

    private void CancelLinkMode()
    {
        _linkSource = null;
        _banner.IsVisible = false;
    }

    private async Task DeleteAsync(VisualNode node)
    {
        if (node.AppId is not { } id) return;
        if (!await DisplayAlertAsync("Delete", $"Delete “{FullText(node)}” and its links?", "Delete", "Cancel")) return;
        await AppServices.Store.DeleteAsync(id);
        if (id == _centreId) _centreId = null;
        await LoadAsync();
    }

    // ------------------------------------------------------------------ card helpers

    private void AddButton(string text, Func<Task> action)
    {
        var b = new Button { Text = text, HeightRequest = 38, Padding = new Thickness(12, 0) };
        b.Clicked += async (_, _) => await action();
        _cardButtons.Children.Add(b);
    }

    private void AddButton(string text, Action action) => AddButton(text, () => { action(); return Task.CompletedTask; });

    private void ShowMessage(string title, string detail, params (string Text, Func<Task> Action)[] actions)
    {
        _cardTitle.Text = title;
        _cardDetail.Text = detail;
        _cardButtons.Children.Clear();
        _suggestions.Children.Clear();
        foreach (var (text, action) in actions) AddButton(text, action);
    }

    private async Task SearchAsync(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2)
        {
            _results.IsVisible = false;
            return;
        }
        try
        {
            var hits = await AppServices.Store.SearchAsync(text.Trim().TrimStart('#', '@'));
            _results.ItemsSource = hits;
            _results.IsVisible = hits.Count > 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PocketGraph: search failed: {ex.Message}");
        }
    }
}
