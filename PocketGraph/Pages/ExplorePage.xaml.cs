using System.Text;
using Relate.Net;
using PocketGraph.Graph;
using PocketGraph.Services;

namespace PocketGraph.Pages;

/// <summary>A Cypher console over your Pocket Graph, with the results as a graph or a table.</summary>
public partial class ExplorePage : ContentPage
{
    private RelateConnection? _conn;      // the Pocket Graph store's reader connection
    private bool _ranOnce;

    /// <summary>Queries that show off Cypher on your own graph, across ideas and tasks.</summary>
    private static readonly (string Title, string Cypher)[] Examples =
    [
        ("Everything", "MATCH (n) OPTIONAL MATCH (n)-[r]->(m) RETURN n, r, m LIMIT 500"),
        ("Tasks I can start now", """
            MATCH (t:Task {done: false})
            WHERE NOT EXISTS { (:Task {done: false})-[:BLOCKS]->(t) }
            RETURN t
            """),
        ("What's waiting on @Anna?", """
            MATCH (p:Person {name: 'Anna'})<-[m:MENTIONS]-(t:Task)
            OPTIONAL MATCH w = (t)-[:BLOCKS*1..30]->(:Task {done: false})
            RETURN p, m, t, w
            """),
        ("Ideas and the tasks they became", "MATCH p = (:Idea)-[:BECAME]->(:Task)-[:MENTIONS|TAGGED|BLOCKS]-() RETURN p"),
        ("Ideas never acted on (table)", """
            MATCH (i:Idea) WHERE NOT (i)-[:BECAME]->(:Task)
            RETURN i.text AS idea, COUNT { (i)--() } AS connections
            ORDER BY connections DESC LIMIT 10
            """),
        ("Topics with the most blocked work (table)", """
            MATCH (x:Topic)<-[:TAGGED]-(t:Task {done: false})
            WHERE EXISTS { (:Task {done: false})-[:BLOCKS]->(t) }
            RETURN '#' + x.name AS topic, count(t) AS blocked
            ORDER BY blocked DESC
            """),
        ("#tomatoes to @Bo: shortest path", """
            MATCH (a:Topic {name: 'tomatoes'}), (b:Person {name: 'Bo'})
            MATCH p = shortestPath((a)-[*..12]-(b))
            RETURN p
            """),
        ("Ideas captured within 20 km of Copenhagen", """
            MATCH (i:Idea)-[r:CAPTURED_AT]->(p:Place)
            WHERE point.distance(p.location, point({latitude: 55.6761, longitude: 12.5683})) < 20000
            RETURN i, r, p
            """),
        ("Places by distance (table)", """
            MATCH (p:Place)
            RETURN p.name AS place,
                   round(point.distance(p.location, point({latitude: 55.6761, longitude: 12.5683})) / 1000) AS km
            ORDER BY km
            """),
        ("When do I get ideas? (table)", "MATCH (i:Idea) RETURN i.created.hour AS hour, count(*) AS ideas ORDER BY hour"),
        ("A syntax error, to see the error report", "MATCH (i:Idea RETURN i"),
    ];

    public ExplorePage()
    {
        InitializeComponent();
        QueryPicker.ItemsSource = Examples.Select(e => e.Title).ToList();
        QueryPicker.SelectedIndex = 0;   // fills in the editor
        SetStatus("Cypher over your Pocket Graph. Pick a query, edit it if you like, and tap Run.");
    }

    // ---------------------------------------------------------------- your graph

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_ranOnce || !Connect()) return;
        _ranOnce = true;
        await RunQueryAsync();
    }

    private bool Connect()
    {
        if (_conn is not null) return true;
        try
        {
            _conn = AppServices.Store.Connection;
            RunButton.IsEnabled = true;
            return true;
        }
        catch (Exception ex)
        {
            ReportError("Could not open your graph", ex);
            return false;
        }
    }

    // ---------------------------------------------------------------- query

    private bool _filling;

    private async void OnQueryChosen(object? sender, EventArgs e)
    {
        if (QueryPicker.SelectedIndex < 0) return;   // edited: "Your own query"
        QueryPicker.Title = "Choose a query";
        _filling = true;
        QueryEditor.Text = Examples[QueryPicker.SelectedIndex].Cypher.Replace("\r", "");
        _filling = false;
        if (_conn is null) return;   // not on screen yet: OnAppearing runs it
        await RunQueryAsync();
    }

    /// <summary>Once the text is edited, it is no longer the query named in the drop-down.</summary>
    private void OnQueryEdited(object? sender, TextChangedEventArgs e)
    {
        if (_filling || QueryPicker.SelectedIndex < 0) return;
        QueryPicker.Title = "Your own query";   // shown in place of the query's name
        QueryPicker.SelectedIndex = -1;
    }

    private async void OnRunClicked(object? sender, EventArgs e)
    {
        if (Connect()) await RunQueryAsync();
    }

    private async Task RunQueryAsync()
    {
        if (_conn is null) return;
        var cypher = QueryEditor.Text ?? "";
        SetBusy(true);
        try
        {
            var conn = _conn;
            var (graph, result) = await Task.Run(() =>
            {
                var r = conn.Query(cypher);
                var g = GraphModel.FromResult(r, conn);
                ForceDirectedLayout.Run(g);
                return (g, r);
            });

            Canvas.Show(graph);
            BuildLegend(graph);
            if (graph.IsEmpty && result.Count > 0) ShowTable(result);
            else ShowDetails(null);

            var msg = $"{graph.Nodes.Count} nodes, {graph.Edges.Count} relationships from {result.Count} rows " +
                      $"in {result.Timings.Elapsed.TotalMilliseconds:0.#} ms.";
            if (graph.IsEmpty && result.Count > 0)
                msg += " No nodes or relationships to draw: the rows are listed as a table.";
            foreach (var note in result.Notifications.Take(3))
                msg += $" ⚠ {note.Severity}: {note.Title}";
            if (result.Counters.ContainsUpdates)
                msg += $" Updates: {result.Counters.NodesCreated} nodes created, {result.Counters.RelationshipsCreated} relationships created.";
            SetStatus(msg);
        }
        catch (RelateException ex)
        {
            ReportQueryError(cypher, ex);
        }
        catch (Exception ex)
        {
            ReportError("Query failed", ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Shows relate's error in full, monospaced so the ^ under the problem lines up, and puts the
    /// editor's cursor where the error is.
    /// </summary>
    private void ReportQueryError(string cypher, RelateException ex)
    {
        Console.Error.WriteLine($"PocketGraph: query failed: {ex}");
        StatusLabel.TextColor = Colors.IndianRed;
        StatusLabel.Text = $"Query failed: {ex.Message.Split('\n')[0]}";
        DetailsTitle.Text = ex.Code.EndsWith("SyntaxError", StringComparison.Ordinal) ? "Syntax error" : "Query failed";
        DetailsBody.Text = $"{ex.Message.TrimEnd()}\n\ncode:       {ex.Code}\nGQLSTATUS:  {ex.GqlStatus}\nstage:      {ex.Stage}";

        // relate quotes the offending line and puts a ^ under the problem.
        var lines = ex.Message.Replace("\r", "").Split('\n');
        int caret = Array.FindIndex(lines, l => l.Trim() == "^");
        if (caret > 0)
        {
            var source = lines[caret - 1];
            int start = cypher.Replace("\r", "").IndexOf(source, StringComparison.Ordinal);
            if (start >= 0)
            {
                QueryEditor.Focus();
                QueryEditor.CursorPosition = start + lines[caret].IndexOf('^');
                QueryEditor.SelectionLength = 0;
            }
        }
    }

    /// <summary>Rows that hold plain values (counts, text, numbers) as a text table.</summary>
    private void ShowTable(QueryResult result)
    {
        const int maxRows = 30, maxWidth = 40;
        var columns = result.Columns;
        var rows = result.Take(maxRows)
            .Select(r => r.Values.Select(v => Clip(GraphModel.FormatValue(v))).ToList())
            .ToList();
        var widths = columns.Select((c, i) => Math.Max(c.Length, rows.Select(r => r[i].Length).DefaultIfEmpty(0).Max())).ToList();
        string Line(IReadOnlyList<string> cells) => string.Join("  ", cells.Select((c, i) => c.PadRight(widths[i]))).TrimEnd();

        var sb = new StringBuilder();
        sb.AppendLine(Line(columns));
        sb.AppendLine(string.Join("  ", widths.Select(w => new string('─', w))));
        foreach (var row in rows) sb.AppendLine(Line(row));
        if (result.Count > maxRows) sb.AppendLine($"… {result.Count - maxRows} more rows");
        DetailsTitle.Text = $"Result: {result.Count} row{(result.Count == 1 ? "" : "s")}";
        DetailsBody.Text = sb.ToString();

        static string Clip(string s) => s.Length <= maxWidth ? s : s[..(maxWidth - 1)] + "…";
    }

    // ---------------------------------------------------------------- side panel

    private void OnItemTapped(object? sender, object? item) => ShowDetails(item);

    private void ShowDetails(object? item)
    {
        var sb = new StringBuilder();
        switch (item)
        {
            case VisualNode n:
                DetailsTitle.Text = n.Labels.Count > 0 ? ":" + string.Join(":", n.Labels) : "(node)";
                sb.AppendLine($"elementId: {n.ElementId}");
                sb.AppendLine($"degree:    {n.Degree}");
                AppendProperties(sb, n.Properties);
                break;
            case VisualEdge r:
                DetailsTitle.Text = $"[:{r.Type}]";
                sb.AppendLine($"elementId: {r.ElementId}");
                sb.AppendLine($"from: {r.Source.Caption}");
                sb.AppendLine($"to:   {r.Target.Caption}");
                AppendProperties(sb, r.Properties);
                break;
            default:
                DetailsTitle.Text = "Details";
                sb.Append("Tap a node or relationship.\nDrag a node to move it; drag the background to pan.");
                break;
        }
        DetailsBody.Text = sb.ToString();
    }

    private static void AppendProperties(StringBuilder sb, IReadOnlyDictionary<string, object?> props)
    {
        sb.AppendLine();
        if (props.Count == 0) { sb.AppendLine("(no properties)"); return; }
        foreach (var (k, v) in props)
        {
            sb.AppendLine($"{k}: {GraphModel.FormatValue(v)}");
        }
    }

    private void BuildLegend(GraphModel graph)
    {
        Legend.Children.Clear();
        foreach (var g in graph.Nodes
                     .GroupBy(n => n.Labels.Count > 0 ? n.Labels[0] : "(no label)")
                     .OrderByDescending(g => g.Count()))
        {
            Legend.Children.Add(new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new Microsoft.Maui.Controls.Shapes.Ellipse
                    {
                        Fill = Canvas.Drawable.ColorForLabels(g.First().Labels),
                        WidthRequest = 12, HeightRequest = 12, VerticalOptions = LayoutOptions.Center,
                    },
                    new Label { Text = $"{g.Key} ({g.Count()})", FontSize = 12 },
                },
            });
        }
        foreach (var g in graph.Edges.GroupBy(e => e.Type).OrderByDescending(g => g.Count()))
        {
            Legend.Children.Add(new Label { Text = $"→ {g.Key} ({g.Count()})", FontSize = 12 });
        }
    }

    // ---------------------------------------------------------------- layout & status

    private bool? _narrow;

    /// <summary>Phones in portrait: put the details panel under the graph.</summary>
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        bool narrow = width < 760;
        if (_narrow == narrow) return;
        _narrow = narrow;

        if (narrow)
        {
            MainGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            MainGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Star), new RowDefinition(new GridLength(200)));
            Grid.SetRow(DetailsPanel, 1); Grid.SetColumn(DetailsPanel, 0);
        }
        else
        {
            MainGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Star));
            MainGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(260)));
            Grid.SetRow(DetailsPanel, 0); Grid.SetColumn(DetailsPanel, 1);
        }
    }

    private void SetBusy(bool busy)
    {
        Busy.IsRunning = busy;
        RunButton.IsEnabled = !busy && _conn is not null;
    }

    private void SetStatus(string text)
    {
        StatusLabel.TextColor = null;
        StatusLabel.Text = text;
        RunButton.IsEnabled = _conn is not null;
    }

    private void ReportError(string what, Exception ex)
    {
        StatusLabel.TextColor = Colors.IndianRed;
        StatusLabel.Text = $"{what}: {AppServices.Describe(ex)}";
    }
}
