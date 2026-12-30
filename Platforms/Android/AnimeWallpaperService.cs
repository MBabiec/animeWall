using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Service.Wallpaper;
using Android.Views;
using AnimeWall.Services;
using Paint = Android.Graphics.Paint;
using AndroidColor = Android.Graphics.Color;

namespace AnimeWall.Platforms.Android;

/// <summary>
/// Live wallpaper: shows images from the folders picked in the app.
/// Advances on a configurable timer and/or on double-tap. Decoding/scanning
/// happen on a background thread; drawing on the main handler.
/// Declared in AndroidManifest.xml (BIND_WALLPAPER + @xml/wallpaper meta-data).
/// </summary>
[Register("com.animewall.app.AnimeWallpaperService")]
[Service(Exported = true, Permission = "android.permission.BIND_WALLPAPER", Label = "AnimeWall")]
[IntentFilter(new[] { "android.service.wallpaper.WallpaperService" })]
public class AnimeWallpaperService : WallpaperService
{
    public override Engine OnCreateEngine() => new AnimeEngine(this);

    public class AnimeEngine : Engine
    {
        private readonly AnimeWallpaperService _service;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private readonly Paint _paint = new(PaintFlags.FilterBitmap);
    private readonly CancellationTokenSource _cts = new();

    private List<ImageItem>? _items;
    private Bitmap? _current;
    private Bitmap? _previous; // kept for crossfade
    private string? _currentUri;
    private int _surfaceW, _surfaceH;
    private bool _visible;
    private bool _loading;
    private long _lastTouchMs, _lastCmdMs, _lastTapAdvanceMs;
    private float _lastTouchX, _lastTouchY;
    private float _lastCmdX, _lastCmdY;
    private int _doubleTapSlopPx;
    private long _fadeStartedMs;

    private readonly Java.Lang.Runnable _advanceRunnable;
    private readonly Java.Lang.Runnable _fadeRunnable;

    public AnimeEngine(AnimeWallpaperService service) : base(service)
    {
        _service = service;
        _advanceRunnable = new Java.Lang.Runnable(() => Advance());
        _fadeRunnable = new Java.Lang.Runnable(FadeStep);
    }

    private Context Ctx => _service;

    public override void OnCreate(ISurfaceHolder surfaceHolder)
    {
        base.OnCreate(surfaceHolder);
        SetTouchEventsEnabled(true);
        _doubleTapSlopPx = Math.Max(ViewConfiguration.Get(Ctx)?.ScaledDoubleTapSlop ?? 120, 120);
    }

    public override void OnSurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
    {
        base.OnSurfaceChanged(holder, format, width, height);
        _surfaceW = width;
        _surfaceH = height;
        if (_current != null) DrawFrame(1f);
    }

    public override void OnSurfaceDestroyed(ISurfaceHolder holder)
    {
        _handler.RemoveCallbacks(_advanceRunnable);
        base.OnSurfaceDestroyed(holder);
    }

    public override void OnVisibilityChanged(bool visible)
    {
        base.OnVisibilityChanged(visible);
        _visible = visible;
        if (visible)
        {
            if (_current == null) Advance();
            else { ScheduleNext(); RefreshItems(); }
        }
        else
        {
            _handler.RemoveCallbacks(_advanceRunnable);
        }
    }

    public override void OnTouchEvent(MotionEvent? e)
    {
        base.OnTouchEvent(e);
        if (e?.ActionMasked != MotionEventActions.Down) return;
        if (!Prefs.DoubleTapEnabled(Ctx)) return;

        var now = JavaSystem.CurrentTimeMillis();
        var (x, y) = (e.GetX(), e.GetY());

        if (TryDoubleTap(ref _lastTouchMs, ref _lastTouchX, ref _lastTouchY, x, y, now))
            TriggerTapAdvance(now);
    }

    public override Bundle? OnCommand(string? action, int x, int y, int z, Bundle? extras, bool resultRequested)
    {
        if (action == WallpaperManager.CommandTap && Prefs.DoubleTapEnabled(Ctx))
        {
            var now = JavaSystem.CurrentTimeMillis();

            if (TryDoubleTap(ref _lastCmdMs, ref _lastCmdX, ref _lastCmdY, x, y, now))
                TriggerTapAdvance(now);
        }
        return base.OnCommand(action, x, y, z, extras, resultRequested);
    }

    private bool TryDoubleTap(ref long lastMs, ref float lastX, ref float lastY, float x, float y, long now)
    {
        var timeoutMs = Math.Max(ViewConfiguration.DoubleTapTimeout, 400);
        var isDoubleTap = now - lastMs < timeoutMs
                          && Math.Abs(x - lastX) < _doubleTapSlopPx
                          && Math.Abs(y - lastY) < _doubleTapSlopPx;
        if (isDoubleTap)
        {
            lastMs = 0;
            return true;
        }
        lastMs = now;
        lastX = x;
        lastY = y;
        return false;
    }

    private void TriggerTapAdvance(long now)
    {
        // Deduplicate launchers that fire both OnTouchEvent and OnCommand for the same double-tap.
        if (!_visible || now - _lastTapAdvanceMs < 400) return;
        _lastTapAdvanceMs = now;
        Advance();
    }

    // ---- scheduling -------------------------------------------------

    private void ScheduleNext()
    {
        _handler.RemoveCallbacks(_advanceRunnable);
        var delay = Prefs.GetDelayMs(Ctx);
        if (delay > 0 && _visible)
            _handler.PostDelayed(_advanceRunnable, delay);
    }

    private void RefreshItems()
    {
        var token = _cts.Token;
        Task.Run(() =>
        {
            var scanned = ImageRepository.Scan(Ctx);
            _handler.Post(() => { if (!token.IsCancellationRequested) _items = scanned; });
        }, token);
    }

    private void Advance()
    {
        if (_loading)
        {
            // Still decoding the previous image (possible at sub-second intervals):
            // re-arm the timer instead of letting the schedule die here.
            ScheduleNext();
            return;
        }
        _loading = true;
        ScheduleNext();
        var token = _cts.Token;
        var targetW = _surfaceW > 0 ? _surfaceW : 1080;
        var targetH = _surfaceH > 0 ? _surfaceH : 1920;

        Task.Run(() =>
        {
            try
            {
                var list = _items;
                if (list == null || list.Count == 0)
                {
                    list = ImageRepository.Scan(Ctx);
                    var scanned = list;
                    _handler.Post(() => _items = scanned);
                }
                if (list.Count == 0)
                {
                    _handler.Post(() => { _loading = false; DrawPlaceholder(); });
                    return;
                }

                var next = ImagePicker.Pick(Ctx, list, _currentUri);
                if (next == null) { _handler.Post(() => _loading = false); return; }

                var bmp = BitmapUtils.LoadDownsampled(Ctx, next.UriString, targetW, targetH);
                if (bmp == null) { _handler.Post(() => _loading = false); return; }

                _handler.Post(() =>
                {
                    _loading = false;
                    var old = _current;
                    _current = bmp;
                    _currentUri = next.UriString;
                    if (Prefs.FadeEnabled(Ctx) && old != null && old != bmp)
                    {
                        Recycle(_previous);
                        _previous = old;
                        StartFade();
                    }
                    else
                    {
                        Recycle(old);
                        DrawFrame(1f);
                    }
                });
            }
            catch
            {
                _handler.Post(() => _loading = false);
            }
        }, token);
    }

    // ---- drawing ----------------------------------------------------

    private void FadeStep()
    {
        var t = (JavaSystem.CurrentTimeMillis() - _fadeStartedMs) / 600f;
        if (t >= 1f) DrawFrame(1f);
        else { DrawFrame(t); _handler.PostDelayed(_fadeRunnable, 16); }
    }

    private void StartFade()
    {
        _fadeStartedMs = JavaSystem.CurrentTimeMillis();
        _handler.RemoveCallbacks(_fadeRunnable);
        _handler.Post(_fadeRunnable);
    }

    private void DrawPlaceholder()
    {
        var holder = SurfaceHolder!;
        Canvas? canvas = null;
        try
        {
            canvas = holder.LockCanvas();
            if (canvas == null) return;
            canvas.DrawColor(new AndroidColor(74, 20, 140));
            using var p = new Paint(PaintFlags.AntiAlias) { Color = AndroidColor.White, TextSize = 54f, TextAlign = Paint.Align.Center };
            const string msg = "Open AnimeWall and add image folders";
            var w = p.MeasureText(msg);
            if (w > canvas.Width - 80) p.TextSize *= (canvas.Width - 80) / w;
            canvas.DrawText(msg, canvas.Width / 2f, canvas.Height / 2f, p);
        }
        finally { if (canvas != null) holder.UnlockCanvasAndPost(canvas!); }
    }

    private void DrawFrame(float fadeProgress)
    {
        var holder = SurfaceHolder!;
        Canvas? canvas = null;
        try
        {
            canvas = holder.LockCanvas();
            if (canvas == null) return;
            canvas.DrawColor(AndroidColor.Black);
            if (_previous != null && fadeProgress < 1f)
            {
                BitmapUtils.DrawCover(canvas, _previous, _paint);
                _paint.Alpha = (int)(255 * fadeProgress);
                BitmapUtils.DrawCover(canvas, _current, _paint);
                _paint.Alpha = 255;
            }
            else
            {
                BitmapUtils.DrawCover(canvas, _current, _paint);
                Recycle(_previous);
                _previous = null;
            }
        }
        finally { if (canvas != null) holder.UnlockCanvasAndPost(canvas!); }
    }

    private static void Recycle(Bitmap? b)
    {
        if (b != null && !b.IsRecycled) b.Recycle();
    }

    public override void OnDestroy()
    {
        _cts.Cancel();
        _handler.RemoveCallbacksAndMessages(null);
        Recycle(_current);
        Recycle(_previous);
        _current = null; _previous = null;
        base.OnDestroy();
    }

    private static class JavaSystem
    {
        public static long CurrentTimeMillis() => Java.Lang.JavaSystem.CurrentTimeMillis();
    }
    }
}
