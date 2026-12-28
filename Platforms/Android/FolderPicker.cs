using Android.App;
using Android.Content;
using Microsoft.Maui.ApplicationModel;
using AndroidUri = global::Android.Net.Uri;

namespace AnimeWall.Platforms.Android;

/// <summary>
/// SAF folder picking: launches ACTION_OPEN_DOCUMENT_TREE and hands the result
/// back to MainPage via a TaskCompletionSource (completed by MainActivity.OnActivityResult).
/// </summary>
public static class FolderPicker
{
    public const int RequestCode = 4242;

    private static TaskCompletionSource<AndroidUri?>? _pending;

    public static async Task<AndroidUri?> PickAsync()
    {
        _pending = new TaskCompletionSource<AndroidUri?>();
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission
                        | ActivityFlags.GrantPersistableUriPermission
                        | ActivityFlags.GrantPrefixUriPermission);
        Platform.AppContext!.StartActivityForResultCompat(intent, RequestCode);
        return await _pending.Task;
    }

    internal static void OnResult(AndroidUri? uri)
    {
        _pending?.TrySetResult(uri);
        _pending = null;
    }
}

internal static class ActivityResultCompat
{
    public static void StartActivityForResultCompat(this Context ctx, Intent intent, int requestCode)
    {
        var activity = Platform.CurrentActivity
            ?? throw new InvalidOperationException("No current Android activity");
        activity.StartActivityForResult(intent, requestCode);
    }
}
