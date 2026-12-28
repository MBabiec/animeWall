using Android.Content;

namespace AnimeWall.Services;

/// <summary>Picks the next image according to the configured ordering mode.</summary>
public static class ImagePicker
{
    private static readonly Random Random = new();

    public static ImageItem? Pick(Context ctx, IReadOnlyList<ImageItem> items, string? currentUri)
    {
        if (items.Count == 0) return null;
        if (items.Count == 1) return items[0];
        return Prefs.GetOrder(ctx) switch
        {
            Prefs.OrderSequential => PickSequential(ctx, items, currentUri),
            Prefs.OrderWeighted => PickWeighted(items, currentUri),
            _ => PickRandom(items, currentUri),
        };
    }

    private static ImageItem PickRandom(IReadOnlyList<ImageItem> items, string? currentUri)
    {
        ImageItem chosen;
        var guard = 0;
        do { chosen = items[Random.Next(items.Count)]; guard++; }
        while (chosen.UriString == currentUri && guard < 10);
        return chosen;
    }

    private static ImageItem PickSequential(Context ctx, IReadOnlyList<ImageItem> items, string? currentUri)
    {
        // items are name-sorted; continue after the last shown URI (persisted),
        // so adding/removing files doesn't restart from the beginning.
        var lastShown = Prefs.Get(ctx).GetString(Prefs.KeySeqUri, null) ?? currentUri;
        var idx = -1;
        for (var i = 0; i < items.Count; i++)
            if (items[i].UriString == lastShown) { idx = i; break; }
        var next = items[(idx + 1) % items.Count];
        Prefs.Get(ctx).Edit().PutString(Prefs.KeySeqUri, next.UriString).Apply();
        return next;
    }

    /// <summary>
    /// Weight decays exponentially with age: weight = 1 + 9*exp(-ageDays/30).
    /// Today ≈ 10x an old file, 30 days ≈ 4.3x, ~90 days ≈ 1.45x.
    /// Recent (last month) images dominate, older ones still appear eventually.
    /// </summary>
    public static double WeightFor(long lastModifiedMs, long nowMs)
    {
        if (lastModifiedMs <= 0) return 1.0;
        var ageDays = Math.Max(0.0, (nowMs - lastModifiedMs) / 86_400_000.0);
        return 1.0 + 9.0 * Math.Exp(-ageDays / 30.0);
    }

    private static ImageItem PickWeighted(IReadOnlyList<ImageItem> items, string? currentUri)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var weights = items.Select(i => WeightFor(i.LastModified, now)).ToArray();
        var total = weights.Sum();

        ImageItem chosen;
        var guard = 0;
        do
        {
            var r = Random.NextDouble() * total;
            var acc = 0.0;
            chosen = items[^1];
            for (var i = 0; i < items.Count; i++)
            {
                acc += weights[i];
                if (r <= acc) { chosen = items[i]; break; }
            }
            guard++;
        } while (chosen.UriString == currentUri && guard < 10);
        return chosen;
    }
}
