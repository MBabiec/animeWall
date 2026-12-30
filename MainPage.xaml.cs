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
    // Interval = numeric value x unit. A month is defined as 30 days.
    private static readonly string[] DelayUnitLabels =
    [
        "milliseconds", "seconds", "minutes", "hours", "days", "months"
    ];

    private static readonly long[] DelayUnitFactorsMs =
    [
        1L,                     // milliseconds
        1_000L,                 // seconds
        60_000L,                // minutes
        3_600_000L,             // hours
        86_400_000L,            // days
        30L * 86_400_000L,      // months (30 days)
    ];

    // Indexes map directly onto Prefs.OrderRandom / OrderSequential / OrderWeighted.
    private static readonly string[] OrderLabels =
    [
        "Random", "Sequential", "Recent-weighted"
    ];

    private bool _loading = true;

    public MainPage()
    {
        InitializeComponent();
        DelayUnitPicker.ItemsSource = DelayUnitLabels;
        OrderPicker.ItemsSource = OrderLabels;
        LoadSettings();
        RefreshFolderList();
        RefreshCount();
        _loading = false;
    }

    // ---- settings wiring -------------------------------------------------

    private void LoadSettings()
    {
        _loading = true;
        var (delayValue, delayUnit) = DecomposeDelay(Prefs.GetDelayMs());
        DelayValueEntry.Text = delayValue.ToString();
        DelayUnitPicker.SelectedIndex = delayUnit;

        var order = Prefs.GetOrder();
        OrderPicker.SelectedIndex = order is >= 0 and < 3 ? order : Prefs.OrderRandom;

        DoubleTapSwitch.IsToggled = Prefs.DoubleTapEnabled();
        FadeSwitch.IsToggled = Prefs.FadeEnabled();
        _loading = false;
    }

    /// <summary>Splits a stored delay into (value, unit), preferring the largest unit it divides evenly.</summary>
    private static (int Value, int UnitIndex) DecomposeDelay(long delayMs)
    {
        if (delayMs <= 0) return (0, 0); // never
        for (var i = DelayUnitFactorsMs.Length - 1; i >= 0; i--)
        {
            var factor = DelayUnitFactorsMs[i];
            if (delayMs % factor == 0 && delayMs / factor is >= 0 and <= 9999)
                return ((int)(delayMs / factor), i);
        }
        return ((int)Math.Round(delayMs / (double)DelayUnitFactorsMs[0]), 0);
    }

    private void SaveDelay()
    {
        if (_loading) return;
        if (!int.TryParse(DelayValueEntry.Text, out var value)) return; // empty/invalid: keep previous setting
        value = Math.Clamp(value, 0, 9999);
        var unit = Math.Clamp(DelayUnitPicker.SelectedIndex, 0, DelayUnitFactorsMs.Length - 1);
        var delayMs = value == 0 ? 0L : value * DelayUnitFactorsMs[unit];
        Prefs.Get().Edit().PutLong(Prefs.KeyDelayMs, delayMs).Apply();
    }

    private void OnDelayValueTextChanged(object? sender, TextChangedEventArgs e)
    {
        // Digits only (the numeric keyboard already limits input; this is belt-and-braces).
        var cleaned = string.Concat((e.NewTextValue ?? "").Where(char.IsDigit));
        if (cleaned != e.NewTextValue && sender is Entry entry)
            entry.Text = cleaned;
    }

    private void OnDelayValueUnfocused(object? sender, FocusEventArgs e) => SaveDelay();

    private void OnDelayValueCompleted(object? sender, EventArgs e) => SaveDelay();

    private void OnDelayUnitChanged(object? sender, EventArgs e) => SaveDelay();

    private void OnOrderChanged(object? sender, EventArgs e)
    {
        if (_loading || OrderPicker.SelectedIndex < 0) return;
        Prefs.Get().Edit().PutInt(Prefs.KeyOrder, OrderPicker.SelectedIndex).Apply();
    }

    private void OnDoubleTapToggled(object? sender, ToggledEventArgs e)
    {
        if (_loading) return;
        Prefs.Get().Edit().PutBoolean(Prefs.KeyDoubleTap, e.Value).Apply();
    }

    private void OnFadeToggled(object? sender, ToggledEventArgs e)
    {
        if (_loading) return;
        Prefs.Get().Edit().PutBoolean(Prefs.KeyFade, e.Value).Apply();
    }

    // Tapping the label/description toggles the adjacent switch (larger touch target).
    private void OnDoubleTapRowTapped(object? sender, TappedEventArgs e) =>
        DoubleTapSwitch.IsToggled = !DoubleTapSwitch.IsToggled;

    private void OnFadeRowTapped(object? sender, TappedEventArgs e) =>
        FadeSwitch.IsToggled = !FadeSwitch.IsToggled;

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

    private static Style? GetStyle(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Style style
            ? style
            : null;

    private void RefreshFolderList()
    {
        FolderList.Children.Clear();
        var folders = Prefs.GetFolders();
        if (folders.Count == 0)
        {
            FolderList.Children.Add(new Label
            {
                Text = "No folders yet — add one below.",
                Style = GetStyle("MutedLabel"),
            });
            return;
        }

        var first = true;
        foreach (var folder in folders)
        {
            var captured = folder;

            if (!first)
                FolderList.Children.Add(new BoxView());
            first = false;

            var row = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8,
                Margin = new Thickness(0, 2),
            };
            row.Add(new Label
            {
                Text = FolderDisplayName(captured),
                Style = GetStyle("FolderNameLabel"),
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
            }, 0);

            var remove = new Microsoft.Maui.Controls.Button
            {
                Text = "Remove",
                Style = GetStyle("RemoveButton"),
            };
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
        var folders = Prefs.GetFolders();
        if (folders.Count == 0) { CountLabel.Text = "No folders selected yet."; return; }

        CountLabel.Text = "Scanning folders…";
        var count = await Task.Run(() => ImageRepository.Scan().Count);
        var imageWord = count == 1 ? "image" : "images";
        var folderWord = folders.Count == 1 ? "folder" : "folders";
        CountLabel.Text = $"{count} {imageWord} in {folders.Count} {folderWord}";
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
