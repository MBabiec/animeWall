using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Net;
using Paint = Android.Graphics.Paint;
using Rect = Android.Graphics.Rect;
using RectF = Android.Graphics.RectF;

namespace AnimeWall.Services;

/// <summary>Downsamples images to roughly screen size (avoids OOM on large photos) and draws them cover-cropped.</summary>
public static class BitmapUtils
{
    public static Bitmap? LoadDownsampled(Context ctx, string uriString, int targetW, int targetH)
    {
        var uri = Android.Net.Uri.Parse(uriString);
        if (uri == null) return null;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            using (var input = ctx.ContentResolver!.OpenInputStream(uri))
            {
                if (input == null) return null;
                BitmapFactory.DecodeStream(input, null, bounds);
            }
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;

            var sample = 1;
            while (bounds.OutWidth / (sample * 2) >= targetW && bounds.OutHeight / (sample * 2) >= targetH)
                sample *= 2;

            var opts = new BitmapFactory.Options { InSampleSize = sample };
            Bitmap? bmp;
            using (var input = ctx.ContentResolver.OpenInputStream(uri))
            {
                if (input == null) return null;
                bmp = BitmapFactory.DecodeStream(input, null, opts);
            }
            if (bmp == null) return null;

            var rotation = ReadExifRotation(ctx, uri);
            if (rotation != 0)
            {
                var m = new Matrix();
                m.PostRotate(rotation);
                var rotated = Bitmap.CreateBitmap(bmp, 0, 0, bmp.Width, bmp.Height, m, true);
                if (!ReferenceEquals(rotated, bmp)) bmp.Recycle();
                bmp = rotated;
            }
            return bmp;
        }
        catch { return null; }
    }

    private static int ReadExifRotation(Context ctx, Android.Net.Uri uri)
    {
        try
        {
            using var input = ctx.ContentResolver!.OpenInputStream(uri);
            if (input == null) return 0;
            var exif = new ExifInterface(input);
            return exif.GetAttributeInt(ExifInterface.TagOrientation, (int)Orientation.Normal) switch
            {
                (int)Orientation.Rotate90 => 90,
                (int)Orientation.Rotate180 => 180,
                (int)Orientation.Rotate270 => 270,
                _ => 0,
            };
        }
        catch { return 0; }
    }

    /// <summary>Draws bmp scaled to cover the whole canvas, centered (center-crop).</summary>
    public static void DrawCover(Canvas canvas, Bitmap? bmp, Paint paint)
    {
        if (bmp == null || canvas.Width <= 0 || canvas.Height <= 0) return;
        var scale = Math.Max((float)canvas.Width / bmp.Width, (float)canvas.Height / bmp.Height);
        var w = bmp.Width * scale;
        var h = bmp.Height * scale;
        var left = (canvas.Width - w) / 2f;
        var top = (canvas.Height - h) / 2f;
        canvas.DrawBitmap(bmp, (Rect?)null, new RectF(left, top, left + w, top + h), paint);
    }
}
