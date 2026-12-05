using PocketGraph.Services;

namespace PocketGraph;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new AppShell()) { Title = "Pocket Graph" };
		// Flush the graph to disk whenever the app goes to the background.
		window.Stopped += (_, _) => AppServices.Checkpoint();
		window.Destroying += (_, _) => AppServices.Checkpoint();
#if WINDOWS
		ShapeLikeAPhone(window);
#endif
		return window;
	}

#if WINDOWS
	/// <summary>
	/// On Windows the app opens as a phone-sized window, so it looks and behaves like the Android app
	/// (the pages switch to their narrow layouts). Maximise it for the desktop layout, or start it
	/// with <c>--desktop</c>.
	/// </summary>
	private static void ShapeLikeAPhone(Window window)
	{
		if (Environment.GetCommandLineArgs().Contains("--desktop", StringComparer.OrdinalIgnoreCase)) return;

		window.Title = "Pocket Graph · desktop preview of the Android app";
		var display = DeviceDisplay.Current.MainDisplayInfo;
		double screenWidth = display.Width / display.Density;
		double screenHeight = display.Height / display.Density;

		// A Pixel-sized phone (412 × 892), shrunk to fit small laptop screens.
		window.Width = 430;
		window.Height = Math.Min(900, screenHeight - 80);
		window.MinimumWidth = 360;
		window.MinimumHeight = 560;
		window.X = Math.Max(0, (screenWidth - window.Width) / 2);
		window.Y = Math.Max(0, (screenHeight - window.Height) / 2 - 20);
	}
#endif
}
