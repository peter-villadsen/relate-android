using System.Runtime.InteropServices;
using Relate.Net;

namespace PocketGraph.Services;

/// <summary>App-wide services: the one graph store, location, navigation and error text.</summary>
public static class AppServices
{
    private static GraphStore? _store;

    public static string StoreFolder => Path.Combine(FileSystem.AppDataDirectory, "pocketgraph");

    /// <summary>The Pocket Graph database, opened on first use and kept open for the app's lifetime.</summary>
    public static GraphStore Store => _store ??= GraphStore.Open(StoreFolder);

    public static bool IsStoreOpen => _store is not null;

    /// <summary>Flushes the store to disk (when the app is backgrounded).</summary>
    public static void Checkpoint()
    {
        try { _store?.Checkpoint(); }
        catch (Exception ex) { Console.Error.WriteLine($"PocketGraph: checkpoint failed: {ex}"); }
    }

    // ------------------------------------------------------------------ navigation

    public static Task ShowInMindMapAsync(string id) =>
        Shell.Current.GoToAsync($"//mindmap?centre={Uri.EscapeDataString(id)}");

    public static Task ShowTaskAsync(string id) =>
        Shell.Current.GoToAsync($"//tasks?select={Uri.EscapeDataString(id)}");

    /// <summary>The task graph focused on a person or topic: what's waiting on them.</summary>
    public static Task ShowWaitingOnAsync(string id) =>
        Shell.Current.GoToAsync($"//tasks?focus={Uri.EscapeDataString(id)}");

    public static Task ShowPathAsync(string fromId, string toId) =>
        Shell.Current.GoToAsync($"//mindmap?from={Uri.EscapeDataString(fromId)}&to={Uri.EscapeDataString(toId)}");

    // ------------------------------------------------------------------ location

    /// <summary>
    /// The current position and a place name (the town, via reverse geocoding), or null when
    /// location is off, denied or unavailable. Never throws.
    /// </summary>
    public static async Task<(GeoPoint Point, string? PlaceName)?> GetLocationAsync()
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }
            if (status != PermissionStatus.Granted) return null;

            var location = await Geolocation.GetLastKnownLocationAsync();
            if (location is null || location.Timestamp < DateTimeOffset.Now.AddMinutes(-15))
            {
                location = await Geolocation.GetLocationAsync(
                    new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(8))) ?? location;
            }
            if (location is null) return null;

            string? place = null;
            try
            {
                var mark = (await Geocoding.GetPlacemarksAsync(location.Latitude, location.Longitude))?.FirstOrDefault();
                place = new[] { mark?.Locality, mark?.SubLocality, mark?.SubAdminArea, mark?.AdminArea }
                    .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            }
            catch (Exception ex)
            {
                // No geocoder (e.g. Windows without a map key): the store falls back to coordinates.
                Console.Error.WriteLine($"PocketGraph: reverse geocoding failed: {ex.Message}");
            }

            return (new GeoPoint(location.Latitude, location.Longitude), place);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PocketGraph: location unavailable: {ex.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------ errors

    /// <summary>A one-line explanation of an exception; the full detail goes to the debug log / logcat.</summary>
    public static string Describe(Exception ex)
    {
        Console.Error.WriteLine($"PocketGraph: {ex}");
        return ex switch
        {
            RelateException re => $"{re.Message} [{re.Code}]",
            DllNotFoundException or PlatformNotSupportedException or BadImageFormatException or TypeInitializationException =>
                $"{ex.GetType().Name}: {ex.GetBaseException().Message} (no relate native library for {RuntimeInformation.RuntimeIdentifier})",
            _ => $"{ex.GetType().Name}: {ex.Message}",
        };
    }
}
