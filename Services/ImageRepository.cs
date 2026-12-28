using Android.Content;
using Android.Database;
using Android.Net;
using Android.Provider;
using Microsoft.Maui.ApplicationModel;

namespace AnimeWall.Services;

public sealed record ImageItem(string UriString, string Name, long LastModified);

/// <summary>Recursively scans the user-selected SAF folders for images, via DocumentsContract (no extra deps).</summary>
public static class ImageRepository
{
    public static List<ImageItem> Scan() => Scan(Platform.AppContext!);

    public static List<ImageItem> Scan(Context ctx)
    {
        var result = new List<ImageItem>();
        var seen = new HashSet<string>();
        foreach (var tree in Prefs.GetFolders(ctx))
        {
            try
            {
                var treeUri = Android.Net.Uri.Parse(tree)!;
                var docId = DocumentsContract.GetTreeDocumentId(treeUri);
                Walk(ctx, treeUri, docId, result, seen, depth: 0);
            }
            catch { /* stale permission / removed folder: skip, others still work */ }
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void Walk(Context ctx, Android.Net.Uri treeUri, string parentDocId,
                             List<ImageItem> result, HashSet<string> seen, int depth)
    {
        if (depth > 12) return;
        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, parentDocId);
        ICursor? cursor = null;
        try
        {
            cursor = ctx.ContentResolver!.Query(childrenUri,
                [DocumentsContract.Document.ColumnDocumentId,
                 DocumentsContract.Document.ColumnDisplayName,
                 DocumentsContract.Document.ColumnMimeType,
                 DocumentsContract.Document.ColumnLastModified], null, null, null);
            if (cursor == null) return;
            while (cursor.MoveToNext())
            {
                try
                {
                    var docId = cursor.GetString(0);
                    var name = cursor.GetString(1) ?? "";
                    var mime = cursor.GetString(2) ?? "";
                    var modified = cursor.IsNull(3) ? 0 : cursor.GetLong(3);
                    if (docId == null) continue;
                    if (mime == DocumentsContract.Document.MimeTypeDir)
                    {
                        Walk(ctx, treeUri, docId, result, seen, depth + 1);
                    }
                    else if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        var uri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, docId)!;
                        var uriString = uri.ToString();
                        if (seen.Add(uriString))
                            result.Add(new ImageItem(uriString, name, modified));
                    }
                }
                catch { /* skip unreadable entry */ }
            }
        }
        catch { }
        finally { cursor?.Close(); }
    }
}
