using PocketGraph.Controls;
using PocketGraph.Graph;
using PocketGraph.Services;

namespace PocketGraph.Pages;

/// <summary>
/// To-dos as a dependency graph. A task is ready when nothing open blocks it; ready tasks are green
/// and at the top, and the list under the graph puts the one that unblocks the most first. Ticking
/// a task off re-lays out the graph and makes the tasks it was holding up light up.
/// Navigated to with <c>?select=id</c>, or <c>?focus=id</c> to show what's waiting on a person or topic.
/// </summary>
public sealed class TasksPage : ContentPage, IQueryAttributable
{
    private const string ShowDonePref = "tasks.showDone";

    private static readonly Color ReadyColor = Color.FromArgb("#2EA043");
    private static readonly Color BlockedColor = Color.FromArgb("#8B95A5");

    private enum Mode { None, After, Blocks, Needs }

    private readonly Entry _entry;
    private readonly Label _banner;
    private readonly Label _summary;
    private readonly Switch _showDone;
    private readonly Picker _focusPicker;
    private IReadOnlyList<FocusOption> _focusOptions = [];
    private string? _focusId;             // person or topic the graph is focused on
    private bool _fillingPicker;
    private readonly GraphCanvas _canvas;
    private readonly Label _cardTitle;
    private readonly Label _cardDetail;
    private readonly FlexLayout _cardButtons;
    private readonly VerticalStackLayout _list;

    private Dictionary<string, TaskItem> _tasks = new();
    private string? _selectedId;
    private Mode _mode;
    private string? _modeTaskId;
    private bool _dirty = true;

    public TasksPage()
    {
        Title = "Tasks";

        _entry = new Entry { Placeholder = "Add a task…  #topic @Person", ReturnType = ReturnType.Done };
        _entry.Completed += async (_, _) => await AddAsync();
        var add = new Button { Text = "Add", Padding = new Thickness(16, 0) };
        add.Clicked += async (_, _) => await AddAsync();

        _banner = new Label
        {
            IsVisible = false,
            Padding = new Thickness(10, 6),
            BackgroundColor = Color.FromArgb("#FF9800"),
            TextColor = Colors.Black,
            FontAttributes = FontAttributes.Bold,
        };
        _banner.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => SetMode(Mode.None)) });

        _summary = new Label { FontSize = 12, TextColor = Colors.Gray };
        _focusPicker = new Picker { Title = "Focus" };
        _focusPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_fillingPicker) return;
            int i = _focusPicker.SelectedIndex;
            _focusId = i > 0 && i - 1 < _focusOptions.Count ? _focusOptions[i - 1].Node.Id : null;
            _selectedId = null;
            await LoadAsync();
        };
        _showDone = new Switch { IsToggled = Preferences.Default.Get(ShowDonePref, false), VerticalOptions = LayoutOptions.Center };
        _showDone.Toggled += async (_, e) =>
        {
            Preferences.Default.Set(ShowDonePref, e.Value);
            await LoadAsync();
        };

        _canvas = new GraphCanvas();
        _canvas.Drawable.CaptionsBelow = true;
        _canvas.Drawable.StyleFor = StyleFor;
        _canvas.Drawable.FitMinZoom = 0.75f;   // readable captions; ready tasks are at the top anyway
        _canvas.ItemTapped += OnItemTapped;

        _cardTitle = new Label { FontSize = 16, FontAttributes = FontAttributes.Bold, MaxLines = 3, LineBreakMode = LineBreakMode.TailTruncation };
        _cardDetail = new Label { FontSize = 12, TextColor = Colors.Gray };
        _cardButtons = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        _list = new VerticalStackLayout { Spacing = 2 };

        var card = new Border
        {
            Padding = 10,
            StrokeThickness = 1,
            MaximumHeightRequest = 240,
            Content = new ScrollView
            {
                Content = new VerticalStackLayout { Spacing = 6, Children = { _summary, _cardTitle, _cardDetail, _cardButtons, _list } },
            },
        };
        card.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb("#DDD"), Color.FromArgb("#444"));

        var entryRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        entryRow.Add(_entry, 0);
        entryRow.Add(add, 1);

        var summaryRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 4 };
        summaryRow.Add(_focusPicker, 0);
        summaryRow.Add(new Label { Text = "Show done", FontSize = 13, VerticalOptions = LayoutOptions.Center }, 1);
        summaryRow.Add(_showDone, 2);

        var grid = new Grid
        {
            Padding = 8,
            RowSpacing = 6,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
        };
        grid.Add(entryRow, 0, 0);
        grid.Add(_banner, 0, 1);
        grid.Add(summaryRow, 0, 2);
        grid.Add(_canvas, 0, 3);
        grid.Add(card, 0, 4);
        Content = grid;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("select", out var id))
        {
            _selectedId = Uri.UnescapeDataString((string)id);
            _dirty = true;
        }
        if (query.TryGetValue("focus", out var focus))
        {
            _focusId = Uri.UnescapeDataString((string)focus);
            _selectedId = null;
            _dirty = true;
        }
        query.Clear();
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
            ShowCard("Could not open your graph", AppServices.Describe(ex));
            return;
        }
        if (_dirty) await LoadAsync();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => _dirty = true;

    // ------------------------------------------------------------------ loading

    /// <param name="pulse">App ids of tasks to draw attention to; the change is animated when given.</param>
    private async Task LoadAsync(IReadOnlyCollection<string>? pulse = null, string? message = null)
    {
        _dirty = false;
        try
        {
            _focusOptions = await AppServices.Store.FocusOptionsAsync();
            if (_focusId is not null && _focusOptions.All(o => o.Node.Id != _focusId)) _focusId = null;   // nothing open left
            FillFocusPicker();
            var board = await AppServices.Store.TaskBoardAsync(_showDone.IsToggled, _focusId);
            // As many 160-wide columns as fit at the minimum zoom (2 on a phone).
            int perRow = Math.Clamp((int)(((_canvas.Width - 52) / 0.75 - 150) / 160) + 1, 2, 6);
            var tasks = board.Tasks.ToDictionary(t => t.Id);
            await Task.Run(() => LayeredLayout.Run(board.Graph, perRow,
                pinTop: n => n.AppId is { } id && tasks.TryGetValue(id, out var t) && t.Done));

            _tasks = tasks;
            if (_selectedId is not null && !_tasks.ContainsKey(_selectedId)) _selectedId = null;
            if (_modeTaskId is not null && !_tasks.ContainsKey(_modeTaskId)) SetMode(Mode.None);

            var selected = board.Graph.Nodes.FirstOrDefault(n => n.AppId is { } id && id == _selectedId);
            if (pulse is null)
            {
                _canvas.Show(board.Graph);
                _canvas.Select(selected);
            }
            else
            {
                var lit = board.Graph.Nodes.Where(n => n.AppId is { } id && pulse.Contains(id)).Select(n => n.ElementId).ToHashSet();
                _canvas.ShowAnimated(board.Graph, lit, selected);
            }

            _summary.Text = board.Tasks.Count == 0
                ? ""
                : $"▶ {board.Count(TaskState.Ready)} ready   ⏳ {board.Count(TaskState.Blocked)} waiting   ✓ {board.Count(TaskState.Done)} done";
            _summary.IsVisible = _summary.Text.Length > 0;

            if (_selectedId is not null) ShowTask(_tasks[_selectedId]);
            else ShowDoNext(board, message);
        }
        catch (Exception ex)
        {
            ShowCard("Something went wrong", AppServices.Describe(ex));
        }
    }

    private void FillFocusPicker()
    {
        _fillingPicker = true;
        _focusPicker.ItemsSource = new[] { "All tasks" }.Concat(_focusOptions.Select(o => o.Display)).ToList();
        int index = _focusOptions.ToList().FindIndex(o => o.Node.Id == _focusId);
        _focusPicker.SelectedIndex = index + 1;   // 0 = all tasks
        _fillingPicker = false;
    }

    private FocusOption? Focus => _focusOptions.FirstOrDefault(o => o.Node.Id == _focusId);

    private NodeStyle? StyleFor(VisualNode node)
    {
        if (node.AppId is not { } id || !_tasks.TryGetValue(id, out var task)) return null;
        return task.State switch
        {
            TaskState.Ready => new NodeStyle(ReadyColor, GraphDrawable.PlayMark, Glow: true),
            TaskState.Done => new NodeStyle(ReadyColor, GraphDrawable.CheckMark, Faded: true),
            _ => new NodeStyle(BlockedColor, task.Blockers.Count.ToString()),
        };
    }

    // ------------------------------------------------------------------ cards

    private void ShowDoNext(TaskBoard board, string? message)
    {
        if (board.Tasks.Count == 0)
        {
            ShowCard("No tasks yet",
                "Add one above. Tasks can wait for other tasks; the ones you can start now turn green and go to the top.",
                ("Load demo tasks", LoadDemoAsync));
            return;
        }

        if (Focus is { } focus)
        {
            ShowFocus(board, focus, message);
            return;
        }

        var ready = board.DoNext.ToList();
        if (ready.Count == 0)
        {
            ShowCard(message ?? "All done 🎉", board.Count(TaskState.Blocked) > 0
                ? "Nothing can start: the open tasks wait for each other in a loop. Remove a dependency to break it."
                : "Every task is ticked off. Add the next one above.");
            return;
        }

        ShowCard(message ?? "Do next", ready[0].Unblocks > 0
            ? $"Start with “{ready[0].Title}”: it unblocks {Plural(ready[0].Unblocks, "task")}."
            : "Everything here can start now. Tap a task to plan what comes after it.");
        foreach (var task in ready.Take(6)) _list.Children.Add(TaskRow(task));
    }

    /// <summary>What's waiting on a person or topic: their tasks, and the open tasks that wait on those.</summary>
    private void ShowFocus(TaskBoard board, FocusOption focus, string? message)
    {
        var name = focus.Display[..focus.Display.LastIndexOf(" (", StringComparison.Ordinal)];
        var shown = board.Graph.Nodes.Select(n => n.AppId).OfType<string>().ToHashSet();
        var inGraph = board.Tasks.Where(t => shown.Contains(t.Id)).ToList();
        int direct = (int)focus.OpenTasks, waiting = inGraph.Count(t => !t.Done) - direct;
        ShowCard(message ?? $"Waiting on {name}",
            $"{Plural(direct, "open task")} involve{(direct == 1 ? "s" : "")} {name}" +
            (waiting > 0 ? $"; {Plural(waiting, "more task")} wait{(waiting == 1 ? "s" : "")} on {(direct == 1 ? "it" : "them")}." : "; nothing else waits on them."),
            ("Show all tasks", async () => { _focusId = null; await LoadAsync(); }));
        foreach (var task in inGraph.Where(t => !t.Done).OrderBy(t => t.State).ThenByDescending(t => t.Unblocks).Take(6))
        {
            _list.Children.Add(TaskRow(task));
        }
    }

    private View TaskRow(TaskItem task)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 8 };
        var done = new Button { Text = "✓", WidthRequest = 40, HeightRequest = 36, Padding = 0 };
        done.Clicked += async (_, _) => await SetDoneAsync(task, true);
        var text = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = task.Title, FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation },
                new Label { Text = task.Detail, FontSize = 11, TextColor = Colors.Gray },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Select(task.Id);
        text.GestureRecognizers.Add(tap);
        row.Add(done, 0);
        row.Add(text, 1);
        return row;
    }

    private void ShowTask(TaskItem task)
    {
        var detail = task.Detail;
        if (task.State == TaskState.Blocked && task.Unblocks > 0) detail += $" · then unblocks {Plural(task.Unblocks, "task")}";
        ShowCard("☑  " + task.Title, detail);
        if (task.Done) AddButton("↺ Reopen", () => SetDoneAsync(task, false));
        else AddButton("✓ Done", () => SetDoneAsync(task, true));
        AddButton("＋ Then…", () => { SetMode(Mode.After, task.Id); _entry.Focus(); });
        AddButton("⛓ Blocks…", () => SetMode(Mode.Blocks, task.Id));
        AddButton("⏮ Needs…", () => SetMode(Mode.Needs, task.Id));
        AddButton("◎ Mind map", () => AppServices.ShowInMindMapAsync(task.Id));
        AddButton("🗑", () => DeleteAsync(task));
    }

    private void ShowEdge(VisualEdge edge)
    {
        if (edge.Source.AppId is not { } a || edge.Target.AppId is not { } b) return;
        ShowCard($"“{edge.Source.Caption}” → “{edge.Target.Caption}”",
            $"“{edge.Source.LongCaption}” has to be done before “{edge.Target.LongCaption}” can start.");
        AddButton("✂ Remove dependency", async () =>
        {
            await AppServices.Store.RemoveBlockAsync(a, b);
            await LoadAsync(pulse: [b]);
        });
    }

    private void ShowCard(string title, string detail, params (string Text, Func<Task> Action)[] actions)
    {
        _cardTitle.Text = title;
        _cardDetail.Text = detail;
        _cardButtons.Children.Clear();
        _list.Children.Clear();
        foreach (var (text, action) in actions) AddButton(text, action);
    }

    private void AddButton(string text, Func<Task> action)
    {
        var b = new Button { Text = text, HeightRequest = 38, Padding = new Thickness(12, 0), Margin = new Thickness(0, 0, 6, 6) };
        b.Clicked += async (_, _) =>
        {
            try { await action(); }
            catch (Exception ex) { ShowCard("Something went wrong", AppServices.Describe(ex)); }
        };
        _cardButtons.Children.Add(b);
    }

    private void AddButton(string text, Action action) => AddButton(text, () => { action(); return Task.CompletedTask; });

    // ------------------------------------------------------------------ interaction

    private async void OnItemTapped(object? sender, object? item)
    {
        if (_mode is Mode.Blocks or Mode.Needs && _modeTaskId is { } source)
        {
            // Only a task ends the mode (or the banner's Cancel); a stray tap or a pan doesn't.
            if (item is not VisualNode { AppId: { } target } || !_tasks.ContainsKey(target)) return;
            var mode = _mode;
            SetMode(Mode.None);
            await AddBlockAsync(mode == Mode.Blocks ? source : target, mode == Mode.Blocks ? target : source);
            return;
        }

        switch (item)
        {
            case VisualNode { AppId: { } id } when _tasks.ContainsKey(id):
                Select(id);
                break;
            case VisualEdge edge:
                _selectedId = null;
                ShowEdge(edge);
                break;
            default:
                _selectedId = null;
                await LoadAsync();
                break;
        }
    }

    private void Select(string id)
    {
        _selectedId = id;
        _canvas.Select(_canvas.Graph?.Nodes.FirstOrDefault(n => n.AppId == id));
        ShowTask(_tasks[id]);
    }

    private void SetMode(Mode mode, string? taskId = null)
    {
        _mode = mode;
        _modeTaskId = mode == Mode.None ? null : taskId;
        var title = taskId is not null && _tasks.TryGetValue(taskId, out var t) ? Shorten(t.Title, 40) : "";
        _banner.Text = mode switch
        {
            Mode.After => $"New tasks come after “{title}”.   ✕ Stop",
            Mode.Blocks => $"Tap the task that waits for “{title}”.   ✕ Cancel",
            Mode.Needs => $"Tap the task “{title}” waits for.   ✕ Cancel",
            _ => "",
        };
        _banner.IsVisible = mode != Mode.None;
    }

    private async Task AddAsync()
    {
        var title = _entry.Text?.Trim();
        if (string.IsNullOrEmpty(title)) return;
        try
        {
            var after = _mode == Mode.After ? _modeTaskId : null;
            var id = await AppServices.Store.AddTaskAsync(title, after);
            _entry.Text = "";
            // Keep chaining: the next task comes after this one.
            if (after is not null) _modeTaskId = id;
            _selectedId = id;
            await LoadAsync(pulse: [id]);
            if (after is not null)
            {
                SetMode(Mode.After, id);
                _entry.Focus();   // the keyboard closes on Enter; bring it back for the next step
            }
        }
        catch (Exception ex)
        {
            ShowCard("Could not add the task", AppServices.Describe(ex));
        }
    }

    private async Task AddBlockAsync(string blockerId, string blockedId)
    {
        var result = await AppServices.Store.AddBlockAsync(blockerId, blockedId);
        string Name(string id) => _tasks.TryGetValue(id, out var t) ? $"“{t.Title}”" : "that task";
        switch (result)
        {
            case BlockResult.WouldLoop:
                await DisplayAlertAsync("That would make a loop",
                    $"{Name(blockerId)} already waits for {Name(blockedId)}, directly or further down the chain. " +
                    "Neither could ever start.", "OK");
                break;
            case BlockResult.AlreadyThere:
                await DisplayAlertAsync("Already there", $"{Name(blockedId)} already waits for {Name(blockerId)}.", "OK");
                break;
            case BlockResult.Added:
                await LoadAsync(pulse: [blockedId]);
                break;
        }
    }

    private async Task SetDoneAsync(TaskItem task, bool done)
    {
        var unlocked = await AppServices.Store.SetDoneAsync(task.Id, done);
        if (!done)
        {
            await LoadAsync(pulse: [task.Id]);
            return;
        }
        _selectedId = null;
        var names = unlocked.Select(id => _tasks.TryGetValue(id, out var t) ? $"“{Shorten(t.Title, 30)}”" : null).OfType<string>().ToList();
        await LoadAsync(pulse: unlocked, message: names.Count == 0
            ? $"✓ {Shorten(task.Title, 40)}"
            : $"✓ Done. Now ready: {string.Join(", ", names)}");
    }

    private async Task DeleteAsync(TaskItem task)
    {
        if (!await DisplayAlertAsync("Delete", $"Delete “{task.Title}” and its dependencies?", "Delete", "Cancel")) return;
        await AppServices.Store.DeleteAsync(task.Id);
        _selectedId = null;
        await LoadAsync();
    }

    private async Task LoadDemoAsync()
    {
        await DemoData.LoadTasksAsync(AppServices.Store);
        await LoadAsync();
    }

    private static string Plural(long n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
