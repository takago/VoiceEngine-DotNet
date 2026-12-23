using System.Globalization;
using System.Text;
using Avalonia.Controls.Documents;
using Inline = Avalonia.Controls.Documents.Inline;
using Avalonia.Media;
using ABitmap = Avalonia.Media.Imaging.Bitmap;
using AImage = Avalonia.Controls.Image;
using NativeBitmap = global::Android.Graphics.Bitmap;
using NativeCanvas = global::Android.Graphics.Canvas;
using NativePaint = global::Android.Graphics.Paint;

namespace VoiceEngine.Chat;

// Use Android's own text shaping and color emoji renderer. No bundled fonts,
// network requests, or changes to the audio engine. Called on the UI thread.
internal static class EmojiInline
{
    const int RasterSize = 64;
    const int CacheLimit = 128;
    sealed record Glyph(ABitmap Bitmap, double Aspect);
    static readonly Dictionary<string, WeakReference<Glyph>> Cache = new(StringComparer.Ordinal);
    // Keep the glyph alive as long as its inline image is alive, even if evicted.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AImage, Glyph> Owners = new();

    internal static IEnumerable<Inline> Runs(string text, double size = 15, IBrush? ink = null, FontFamily? font = null)
    {
        var ordinary = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(text);
        Run TextRun(string value)
        {
            var run = new Run(value);
            if (ink != null) run.Foreground = ink;
            if (font != null) run.FontFamily = font;
            return run;
        }
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            var glyph = IsEmoji(element) ? GetGlyph(element) : null;
            if (glyph == null) { ordinary.Append(element); continue; }
            if (ordinary.Length != 0) { yield return TextRun(ordinary.ToString()); ordinary.Clear(); }
            var image = new AImage { Source = glyph.Bitmap, Width = size * 1.18 * glyph.Aspect,
                Height = size * 1.18, Stretch = Stretch.Uniform };
            Owners.Add(image, glyph);
            Avalonia.Automation.AutomationProperties.SetName(image, element);
            yield return new InlineUIContainer { Child = image };
        }
        if (ordinary.Length != 0) yield return TextRun(ordinary.ToString());
    }

    // Work on extended grapheme clusters, not UTF-16 chars: flags, skin tones,
    // variation selectors, keycaps and ZWJ sequences stay together.
    internal static bool IsEmoji(string cluster)
    {
        bool emoji = false, textPresentation = false;
        foreach (var rune in cluster.EnumerateRunes())
        {
            int c = rune.Value;
            if (c == 0xFE0E) textPresentation = true;
            if (c == 0xFE0F || c == 0x20E3 || c is >= 0x1F000 and <= 0x1FAFF ||
                c is 0x231A or 0x231B or 0x23E9 or 0x23EA or 0x23EB or 0x23EC or 0x23F0 or 0x23F3
                or 0x25FD or 0x25FE or 0x2614 or 0x2615 or 0x2648 or 0x2649 or 0x264A or 0x264B or 0x264C or 0x264D
                or 0x264E or 0x264F or 0x2650 or 0x2651 or 0x2652 or 0x2653 or 0x267F or 0x2693 or 0x26A1
                or 0x26AA or 0x26AB or 0x26BD or 0x26BE or 0x26C4 or 0x26C5 or 0x26CE or 0x26D4 or 0x26EA
                or 0x26F2 or 0x26F3 or 0x26F5 or 0x26FA or 0x26FD or 0x2705 or 0x270A or 0x270B or 0x2728
                or 0x274C or 0x274E or 0x2753 or 0x2754 or 0x2755 or 0x2757 or 0x2795 or 0x2796 or 0x2797
                or 0x27B0 or 0x27BF or 0x2B1B or 0x2B1C or 0x2B50 or 0x2B55)
                emoji = true;
        }
        return emoji && !textPresentation;
    }

    static Glyph? GetGlyph(string text)
    {
        if (Cache.TryGetValue(text, out var weak) && weak.TryGetTarget(out var cached)) return cached;
        try
        {
            using var paint = new NativePaint(global::Android.Graphics.PaintFlags.AntiAlias) {
                TextSize = RasterSize, Color = global::Android.Graphics.Color.Gray
            };
            paint.SetTypeface(global::Android.Graphics.Typeface.Default);
            // Do not replace unsupported sequences with our own tofu bitmap.
            if (!paint.HasGlyph(text)) return null;
            float advance = paint.MeasureText(text);
            if (!float.IsFinite(advance) || advance <= 0 || advance > RasterSize * 8) return null;
            using var metrics = paint.GetFontMetrics();
            if (metrics == null) return null;
            const int pad = 4;
            int width = Math.Max(1, (int)Math.Ceiling(advance) + 2 * pad);
            int height = Math.Max(1, (int)Math.Ceiling(metrics.Bottom - metrics.Top) + 2 * pad);
            if (height > RasterSize * 4) return null;
            using var bitmap = NativeBitmap.CreateBitmap(width, height, NativeBitmap.Config.Argb8888!);
            if (bitmap == null) return null;
            using var canvas = new NativeCanvas(bitmap);
            canvas.DrawText(text, pad, pad - metrics.Top, paint);
            using var png = new MemoryStream();
            if (!bitmap.Compress(NativeBitmap.CompressFormat.Png!, 100, png)) return null;
            png.Position = 0;
            var glyph = new Glyph(new ABitmap(png), (double)width / height);
            if (Cache.Count >= CacheLimit)
            {
                foreach (var key in Cache.Where(pair => !pair.Value.TryGetTarget(out _)).Select(pair => pair.Key).ToArray())
                    Cache.Remove(key);
                if (Cache.Count >= CacheLimit) Cache.Remove(Cache.Keys.First());
            }
            Cache[text] = new WeakReference<Glyph>(glyph);
            return glyph;
        }
        catch (Exception) { return null; } // Rendering failure must not interrupt chat.
    }
}
