using Android.Content;
using Microsoft.Maui.ApplicationModel;

namespace AnimeWall.Services;

/// <summary>All settings, shared by the MAUI UI and the wallpaper engine (same SharedPreferences file).</summary>
public static class Prefs
{
    public const string Name = "animewall_prefs";

    public const string KeyFolders = "folders"; // newline-separated SAF tree URIs
    public const string KeyDelayMs = "delay_ms";
    public const string KeyOrder = "order"; // 0 random | 1 sequential | 2 weighted
    public const string KeyDoubleTap = "double_tap";
    public const string KeyFade = "fade";
    public const string KeySeqUri = "seq_uri";

    public const int OrderRandom = 0;
    public const int OrderSequential = 1;
    public const int OrderWeighted = 2;

    public static ISharedPreferences Get() =>
        Platform.AppContext!.GetSharedPreferences(Name, FileCreationMode.Private);

    public static ISharedPreferences Get(Context ctx) =>
        ctx.GetSharedPreferences(Name, FileCreationMode.Private);

    public static List<string> GetFolders() => Parse(Get().GetString(KeyFolders, ""));

    public static List<string> GetFolders(Context ctx) => Parse(Get(ctx).GetString(KeyFolders, ""));

    private static List<string> Parse(string? raw) =>
        (raw ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static void SetFolders(IEnumerable<string> folders) =>
        Get().Edit().PutString(KeyFolders, string.Join("\n", folders)).Apply();

    public static long GetDelayMs() => Get().GetLong(KeyDelayMs, 60_000L);
    public static long GetDelayMs(Context ctx) => Get(ctx).GetLong(KeyDelayMs, 60_000L);

    public static int GetOrder() => Get().GetInt(KeyOrder, OrderWeighted);
    public static int GetOrder(Context ctx) => Get(ctx).GetInt(KeyOrder, OrderWeighted);

    public static bool DoubleTapEnabled() => Get().GetBoolean(KeyDoubleTap, true);
    public static bool DoubleTapEnabled(Context ctx) => Get(ctx).GetBoolean(KeyDoubleTap, true);

    public static bool FadeEnabled() => Get().GetBoolean(KeyFade, true);
    public static bool FadeEnabled(Context ctx) => Get(ctx).GetBoolean(KeyFade, true);
}
