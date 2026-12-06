namespace Droid;

[Activity(Label = "Relate .cl spike", MainLauncher = true)]
public class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var text = new TextView(this) { TextSize = 11 };
        SetContentView(new ScrollView(this) { }.Also(s => s.AddView(text)));
        // App-specific external storage: adb can push and pull here without root.
        var dir = GetExternalFilesDir(null)!.AbsolutePath;
        var lines = new List<string>();
        Task.Run(() =>
        {
            ClSpike.SpikeTests.Run(dir, "android", l => { lines.Add(l); Android.Util.Log.Info("CLSPIKE", l); });
            File.WriteAllLines(Path.Combine(dir, "result.txt"), lines);
            Android.Util.Log.Info("CLSPIKE", "DONE");
            RunOnUiThread(() => text.Text = string.Join("\n", lines));
        });
    }
}

static class Ext { public static T Also<T>(this T t, Action<T> a) { a(t); return t; } }
