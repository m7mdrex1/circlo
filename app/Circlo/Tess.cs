using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tesseract;
using Drawing = System.Drawing;

namespace Circlo
{
    /// <summary>
    /// Tesseract (tessdata_best Arabic model) used to re-read single right-to-left lines that
    /// Windows OCR has already located. Lines are read in parallel from a small engine pool.
    /// </summary>
    internal static class Tess
    {
        private const double Scale = 3.0; // Tesseract wants ~30px glyphs; screen text is ~10-16px
        private static readonly ConcurrentBag<TesseractEngine> Pool = new ConcurrentBag<TesseractEngine>();
        private static bool _failed;

        private static TesseractEngine Rent()
        {
            if (Pool.TryTake(out var e)) return e;
            if (_failed) return null;
            try
            {
                // Arabic only: mixing in English makes some Arabic words come back as Latin junk.
                // The Arabic model still reads digits and punctuation.
                e = new TesseractEngine(Path.Combine(AppContext.BaseDirectory, "tessdata"), "ara", EngineMode.LstmOnly);
                return e;
            }
            catch { _failed = true; return null; }
        }

        /// <summary>Re-reads many lines in parallel; result[i] is null when line i could not be improved.</summary>
        public static List<(string Text, Drawing.RectangleF Box)>[] RereadLines(Drawing.Bitmap shot, IList<Drawing.RectangleF> lines, System.Threading.CancellationToken token)
        {
            var results = new List<(string, Drawing.RectangleF)>[lines.Count];
            if (lines.Count == 0) return results;

            // Crop and enlarge on this thread (GDI+ bitmaps are not thread-safe), then OCR in parallel.
            var crops = new (byte[] Png, Drawing.Rectangle Rect)?[lines.Count];
            for (int i = 0; i < lines.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                crops[i] = Crop(shot, lines[i]);
            }

            System.Threading.Tasks.Parallel.For(0, lines.Count, new System.Threading.Tasks.ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
            {
                if (crops[i] is not { } c) return;
                var engine = Rent();
                if (engine == null) return;
                try { results[i] = Read(engine, c.Png, c.Rect); }
                catch { }
                finally { Pool.Add(engine); }
            });
            return results;
        }

        private static (byte[], Drawing.Rectangle)? Crop(Drawing.Bitmap shot, Drawing.RectangleF line)
        {
            float pad = Math.Max(4, line.Height * 0.35f);
            var r = Drawing.Rectangle.Round(Drawing.RectangleF.FromLTRB(
                Math.Max(0, line.Left - pad), Math.Max(0, line.Top - pad),
                Math.Min(shot.Width, line.Right + pad), Math.Min(shot.Height, line.Bottom + pad)));
            if (r.Width < 4 || r.Height < 4) return null;

            using var big = new Drawing.Bitmap((int)(r.Width * Scale), (int)(r.Height * Scale));
            // Tesseract is trained on dark text on light paper: draw the line in grayscale and invert
            // it when the background is dark (dark themes, video titles).
            bool invert = MeanLuminance(shot, r) < 128;
            float k = invert ? -1f : 1f, o = invert ? 1f : 0f;
            var gray = new Drawing.Imaging.ColorMatrix(new[]
            {
                new[] { 0.299f * k, 0.299f * k, 0.299f * k, 0, 0 },
                new[] { 0.587f * k, 0.587f * k, 0.587f * k, 0, 0 },
                new[] { 0.114f * k, 0.114f * k, 0.114f * k, 0, 0 },
                new[] { 0f, 0, 0, 1, 0 },
                new[] { o, o, o, 0, 1 }
            });
            using (var attrs = new Drawing.Imaging.ImageAttributes())
            using (var g = Drawing.Graphics.FromImage(big))
            {
                attrs.SetColorMatrix(gray);
                g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(shot, new Drawing.Rectangle(0, 0, big.Width, big.Height), r.X, r.Y, r.Width, r.Height, Drawing.GraphicsUnit.Pixel, attrs);
            }
            using var ms = new MemoryStream();
            big.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return (ms.ToArray(), r);
        }

        private static List<(string, Drawing.RectangleF)> Read(TesseractEngine engine, byte[] png, Drawing.Rectangle r)
        {
            using var pix = Pix.LoadFromMemory(png);
            using var page = engine.Process(pix, PageSegMode.SingleLine);
            var words = new List<(string, Drawing.RectangleF)>();
            float confSum = 0; int confN = 0;
            using var it = page.GetIterator();
            it.Begin();
            do
            {
                string text = Clean(it.GetText(PageIteratorLevel.Word));
                if (text.Length == 0 || !it.TryGetBoundingBox(PageIteratorLevel.Word, out var b)) continue;
                float conf = it.GetConfidence(PageIteratorLevel.Word);
                confSum += conf; confN++;
                if (conf < 5) continue;
                words.Add((text, new Drawing.RectangleF(r.X + (float)(b.X1 / Scale), r.Y + (float)(b.Y1 / Scale), (float)(b.Width / Scale), (float)(b.Height / Scale))));
            } while (it.Next(PageIteratorLevel.Word));
            // Only replace Windows' reading when Tesseract is reasonably sure of the line.
            return words.Count > 0 && confN > 0 && confSum / confN >= 60 ? words : null;
        }

        private static double MeanLuminance(Drawing.Bitmap bmp, Drawing.Rectangle r)
        {
            double sum = 0; int n = 0;
            int step = Math.Max(1, Math.Min(r.Width, r.Height) / 12);
            for (int y = r.Top; y < r.Bottom; y += step)
                for (int x = r.Left; x < r.Right; x += step)
                {
                    var c = bmp.GetPixel(x, y);
                    sum += 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; n++;
                }
            return n == 0 ? 255 : sum / n;
        }

        /// <summary>Drops the invisible direction marks Tesseract adds around embedded numbers.</summary>
        private static string Clean(string s) =>
            new string((s ?? "").Where(ch => ch != '‎' && ch != '‏' && ch != '‪' && ch != '‫' && ch != '‬' && ch != '‭' && ch != '‮' && ch != '⁦' && ch != '⁧' && ch != '⁨' && ch != '⁩').ToArray()).Trim();
    }
}

