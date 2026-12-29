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

    /// <summary>Local calendar day of a timestamp, as DateTime ticks (0 if unknown).</summary>
    public static long DayKey(long lastModifiedMs) =>
        lastModifiedMs <= 0
            ? 0
            : DateTimeOffset.FromUnixTimeMilliseconds(lastModifiedMs).ToLocalTime().Date.Ticks;

    /// <summary>
    /// Linear weight for one day, between the oldest and newest day in the set:
    /// the oldest day weighs 1x, the newest day weighs 3x, days in between scale
    /// linearly by date. weight = 1 + 2 * (day - oldestDay) / (newestDay - oldestDay)
    /// </summary>
    public static double WeightForDay(long dayTicks, long oldestDayTicks, long newestDayTicks)
    {
        if (newestDayTicks <= oldestDayTicks) return 1.0;
        var t = (dayTicks - oldestDayTicks) / (double)(newestDayTicks - oldestDayTicks);
        return 1.0 + 2.0 * Math.Clamp(t, 0.0, 1.0);
    }

    /// <summary>
    /// Two-stage pick: (1) group images by local calendar day and pick a day with
    /// probability scaled linearly from 1x (oldest day) to 3x (newest day);
    /// (2) pick uniformly within that day. So all images from the same day are
    /// equally likely. Unknown timestamps join the oldest day's group.
    /// </summary>
    private static ImageItem PickWeighted(IReadOnlyList<ImageItem> items, string? currentUri)
    {
        var knownDays = items.Where(i => i.LastModified > 0)
                             .Select(i => DayKey(i.LastModified)).ToArray();
        var oldestDay = knownDays.Length > 0 ? knownDays.Min() : 0;
        var newestDay = knownDays.Length > 0 ? knownDays.Max() : 0;

        var groups = new Dictionary<long, List<int>>();
        for (var i = 0; i < items.Count; i++)
        {
            var key = items[i].LastModified > 0 ? DayKey(items[i].LastModified) : oldestDay;
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = new List<int>();
            group.Add(i);
        }

        var dayKeys = groups.Keys.ToArray();
        var dayWeights = dayKeys.Select(d => WeightForDay(d, oldestDay, newestDay)).ToArray();
        var total = dayWeights.Sum();

        ImageItem chosen;
        var guard = 0;
        do
        {
            var r = Random.NextDouble() * total;
            var acc = 0.0;
            var pickedDay = dayKeys[^1];
            for (var i = 0; i < dayKeys.Length; i++)
            {
                acc += dayWeights[i];
                if (r <= acc) { pickedDay = dayKeys[i]; break; }
            }
            var group = groups[pickedDay];
            chosen = items[group[Random.Next(group.Count)]];
            guard++;
        } while (chosen.UriString == currentUri && guard < 10);
        return chosen;
    }
}
