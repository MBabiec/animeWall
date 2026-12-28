using Android.Content;
using Android.Provider;
using Android.Widget;
using AnimeWall.Platforms.Android;
using AnimeWall.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using WallpaperManager = Android.App.WallpaperManager;

namespace AnimeWall;

public partial class MainPage : ContentPage
{
    private static readonly string[] DelayLabels =
    [
        "Never (only on double-tap)", "3 seconds", "10 seconds", "30 seconds", "1 minute",
        "2 minutes", "5 minutes", "15 minutes", "30 minutes", "1 hour"
    ];

    private static readonly long[] DelayValues =
    [
        0L, 3_000L, 10_000L, 30_000L, 60_000L, 120_000L, 300_000L, 900_000L, 1_800_000L, 3_600_000L
    ];

    private bool _loading = true;

    public MainPage()
    {
        InitializeComponent();
        DelayPicker.ItemsSource = DelayLabels;
        LoadSettings();
        RefreshFolderList();
        RefreshCount();
        _loading = false;
    }

    // ---- settings wiring -------------------------------------------------

    private void LoadSettings()
    {
        _loading = true;
        var delay = Prefs.GetDelayMs();
        var pos = Array.IndexOf(DelayValues, delay);
        DelayPicker.SelectedIndex = pos >= 0 ? pos : 3;
        switch (Prefs.GetOrder())
        {
            case Prefs.OrderSequential: OrderSequential.IsChecked = true; break;
            case Prefs.OrderWeighted: OrderWeighted.IsChecked = true; break;
            default: OrderRandom.IsChecked = true; break;
        }
        DoubleTapCheck.IsChecked = Prefs.DoubleTapEnabled();
        FadeCheck.IsChecked = Prefs.FadeEnabled();
        _loading = false;
    }

    private void OnDelayChanged(object? sender, EventArgs e)
    {
        if (_loading || DelayPicker.SelectedIndex < 0) return;
        Prefs.Get().Edit().PutLong(Prefs.KeyDelayMs, DelayValues[DelayPicker.SelectedIndex]).Apply();
    }

    private void OnOrderChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (_loading || !e.Value) return;
        var order = sender == OrderSequential ? Prefs.OrderSequential
            : sender == OrderWeighted ? Prefs.OrderWeighted
            : Prefs.OrderRandom;
        Prefs.Get().Edit().PutInt(Prefs.KeyOrder, order).Apply();
    }

    private void OnDoubleTapChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (_loading) return;
        Prefs.Get().Edit().PutBoolean(Prefs.KeyDoubleTap, e.Value).Apply();
    }

    private void OnFadeChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (_loading) return;
        Prefs.Get().Edit().PutBoolean(Prefs.KeyFade, e.Value).Apply();
    }

    // ---- folders ----------------------------------------------------------

    private async void OnAddFolderClicked(object? sender, EventArgs e)
    {
        try
        {
            var uri = await FolderPicker.PickAsync();
            if (uri == null) return;
            var folders = Prefs.GetFolders();
            var s = uri.ToString();
            if (!folders.Contains(s))
            {
                folders.Add(s);
                Prefs.SetFolders(folders);
            }
            RefreshFolderList();
            RefreshCount();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Could not add folder", ex.Message, "OK");
        }
    }

    private void RefreshFolderList()
    {
        FolderList.Children.Clear();
        var folders = Prefs.GetFolders();
        if (folders.Count == 0)
        {
            FolderList.Children.Add(new Label { Text = "No folders yet — tap “Add folder…” below.", TextColor = Colors.Grey });
            return;
        }
        foreach (var folder in folders)
        {
            var captured = folder;
            var row = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
            row.Add(new Label { Text = FolderDisplayName(captured), VerticalTextAlignment = TextAlignment.Center }, 0);
            var remove = new Microsoft.Maui.Controls.Button { Text = "Remove" };
            remove.Clicked += (_, _) =>
            {
                try
                {
                    var uri = Android.Net.Uri.Parse(captured);
                    if (uri != null)
                        Platform.AppContext!.ContentResolver!.ReleasePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission);
                }
                catch { }
                var current = Prefs.GetFolders();
                current.Remove(captured);
                Prefs.SetFolders(current);
                RefreshFolderList();
                RefreshCount();
            };
            row.Add(remove, 1);
            FolderList.Children.Add(row);
        }
    }

    private async void RefreshCount()
    {
        CountLabel.Text = "Scanning folders…";
        var folders = Prefs.GetFolders();
        if (folders.Count == 0) { CountLabel.Text = "No folders selected yet."; return; }
        var count = await Task.Run(() => ImageRepository.Scan().Count);
        CountLabel.Text = $"Found {count} image(s) in {folders.Count} folder(s).";
    }

    private static string FolderDisplayName(string treeUriString)
    {
        try
        {
            var uri = Android.Net.Uri.Parse(treeUriString)!;
            var docId = DocumentsContract.GetTreeDocumentId(uri) ?? "";
            var colon = docId.LastIndexOf(':');
            var path = colon >= 0 ? docId[(colon + 1)..] : docId;
            return string.IsNullOrEmpty(path) ? docId : path;
        }
        catch { return treeUriString; }
    }

    // ---- set wallpaper ------------------------------------------------------

    private void OnSetWallpaperClicked(object? sender, EventArgs e)
    {
        var activity = Platform.CurrentActivity;
        Context ctx = activity ?? Platform.AppContext!;
        bool needsNewTask = activity is null;

        var component = new ComponentName(ctx.PackageName!, "com.animewall.app.AnimeWallpaperService");

        // 1. Direct live-wallpaper preview for your service
        var changeIntent = new Intent(WallpaperManager.ActionChangeLiveWallpaper);
        changeIntent.PutExtra(WallpaperManager.ExtraLiveWallpaperComponent, component);
        if (needsNewTask) changeIntent.AddFlags(ActivityFlags.NewTask);

        if (TryStart(ctx, changeIntent))
            return;

        // 2. System live-wallpaper picker
        var chooserIntent = new Intent(WallpaperManager.ActionLiveWallpaperChooser);
        if (needsNewTask) chooserIntent.AddFlags(ActivityFlags.NewTask);

        if (TryStart(ctx, chooserIntent))
            return;

        // 3. OEM / MIUI & HyperOS fallbacks (Themes app -> general Settings)
        Intent[] oemFallbacks =
        [
            CreatePackageLaunchIntent(ctx, "com.android.thememanager", needsNewTask), // MIUI / HyperOS Themes
        CreateSettingsIntent(Android.Provider.Settings.ActionSettings, needsNewTask)
        ];

        foreach (var fallback in oemFallbacks)
        {
            if (fallback is not null && TryStart(ctx, fallback))
                return;
        }

        // 4. Last resort: show instructions / toast telling the user to pick it from Themes or Home screen long-press
        MainThread.BeginInvokeOnMainThread(() =>
            Toast.MakeText(ctx, "Open Themes or long-press your home screen to select the live wallpaper.", ToastLength.Long)?.Show());
    }

    private static bool TryStart(Context ctx, Intent intent)
    {
        try
        {
            ctx.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }

    private static Intent? CreatePackageLaunchIntent(Context ctx, string packageName, bool needsNewTask)
    {
        var intent = ctx.PackageManager?.GetLaunchIntentForPackage(packageName);
        if (intent is null)
            return null;
        if (needsNewTask)
            intent.AddFlags(ActivityFlags.NewTask);
        return intent;
    }

    private static Intent CreateSettingsIntent(string action, bool needsNewTask)
    {
        var intent = new Intent(action);
        if (needsNewTask)
            intent.AddFlags(ActivityFlags.NewTask);
        return intent;
    }
}
