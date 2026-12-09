using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using WinRT;
using Drawing = System.Drawing;

namespace Circlo
{
    /// <summary>One recognised word, in screenshot pixel coordinates, with its line for reading order.</summary>
    public record OcrWord(string Text, Drawing.RectangleF Bounds, int Line, bool Rtl, int Block);

    internal static class Ocr
    {
        private const double Upscale = 2.0;

        private record OcrLine(List<(string Text, Drawing.RectangleF Box)> Words, Drawing.RectangleF Box, bool Latin);

        /// <summary>
        /// Runs Windows' on-device OCR with every installed recognizer language (e.g. English and Arabic)
        /// and merges the results: where two languages read the same line, the reading in that
        /// line's own script wins.
        /// </summary>
        public static async Task<List<OcrWord>> WordsAsync(Drawing.Bitmap bmp, System.Threading.CancellationToken token = default)
        {
            var langs = OcrEngine.AvailableRecognizerLanguages.ToList();
            if (langs.Count == 0) return new List<OcrWord>();

            // Screen text is small; Windows OCR (Arabic especially) reads far better when it is enlarged.
            token.ThrowIfCancellationRequested();
            double want = double.TryParse(Environment.GetEnvironmentVariable("PULP_OCR_SCALE"), out var v)
                && double.IsFinite(v) && v > 0 ? v : Upscale;
            double scale = Math.Min(want, (double)OcrEngine.MaxImageDimension / Math.Max(bmp.Width, bmp.Height));
            int width = Math.Max(1, (int)(bmp.Width * scale));
            int height = Math.Max(1, (int)(bmp.Height * scale));
            using var soft = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
            DrawScaledPixels(bmp, soft);

            // Read with each language; Latin-script engines go first so other scripts can override them.
            var perEngine = new List<List<OcrLine>>();
            foreach (var lang in langs.OrderBy(l => IsLatinLanguage(l.LanguageTag) ? 0 : 1))
            {
                token.ThrowIfCancellationRequested();
                var engine = OcrEngine.TryCreateFromLanguage(lang);
                if (engine == null) continue;
                var result = await engine.RecognizeAsync(soft).AsTask(token);
                bool latinEngine = IsLatinLanguage(lang.LanguageTag);
                perEngine.Add(result.Lines.Where(l => l.Words.Count > 0).Select(l =>
                {
                    var ws = l.Words.Select(w => (w.Text, new Drawing.RectangleF(
                        (float)(w.BoundingRect.X / scale), (float)(w.BoundingRect.Y / scale),
                        (float)(w.BoundingRect.Width / scale), (float)(w.BoundingRect.Height / scale)))).ToList();
                    var box = ws.Select(w => w.Item2).Aggregate(Drawing.RectangleF.Union);
                    return new OcrLine(ws, box, latinEngine);
                }).Where(l => l.Words.Count > 0).ToList());
            }

            // Latin-engine words, to restore English words inside Arabic lines (the Arabic engines garble them).
            var latinWords = perEngine.Where(e => e.Count > 0 && e[0].Latin).SelectMany(e => e).SelectMany(l => l.Words).ToList();

            var merged = new List<OcrLine>();
            foreach (var lines in perEngine)
            {
                foreach (var line in lines)
                {
                    var overlapping = merged.Where(m => Overlap(m.Box, line.Box) > 0.5).ToList();
                    if (overlapping.Count == 0) { merged.Add(line); continue; }
                    // A non-Latin engine wins where its line really is in its script (e.g. Arabic letters).
                    if (!line.Latin && HasNonLatinLetters(string.Concat(line.Words.Select(w => w.Text))))
                    {
                        foreach (var o in overlapping) merged.Remove(o);
                        merged.Add(line);
                    }
                }
            }

            // A "line" spanning a wide gap is really two things side by side (table cells, columns,
            // a label and its value): split it so selection and blocks keep them apart.
            merged = merged.SelectMany(SplitAtGaps).ToList();

            // Windows' Arabic model confuses letter dots (ب/ت/ن/ي, ف/ق); re-read Arabic lines with Tesseract.
            if (Environment.GetEnvironmentVariable("PULP_NO_TESS") == null)
            {
                var rtlIdx = Enumerable.Range(0, merged.Count).Where(i => IsRtl(string.Concat(merged[i].Words.Select(w => w.Text)))).ToList();
                if (rtlIdx.Count > 0)
                {
                    var reread = await Task.Run(() => Tess.RereadLines(bmp, rtlIdx.Select(i => merged[i].Box).ToList(), token), token);
                    for (int k = 0; k < rtlIdx.Count; k++)
                        if (reread[k] != null) merged[rtlIdx[k]] = merged[rtlIdx[k]] with { Words = reread[k] };
                }
            }
            for (int i = 0; i < merged.Count; i++)
                if (!merged[i].Latin) merged[i] = merged[i] with { Words = RestoreLatin(merged[i].Words, latinWords) };

            // Group lines into text blocks (paragraphs, columns, cells) so reading order and
            // selection follow each block instead of running straight across the screen.
            var blockOf = Blocks(merged);
            // Blocks whose first lines sit side by side (table cells, tabs) form a row, read left to
            // right, or right to left on a mostly Arabic screen; rows go top to bottom.
            bool rtlPage = merged.Count(l => IsRtl(string.Concat(l.Words.Select(w => w.Text)))) * 2 > merged.Count;
            var blocks = Enumerable.Range(0, merged.Count).GroupBy(i => blockOf[i])
                .Select(g => (Lines: g.OrderBy(i => merged[i].Box.Top).ToList(), Top: g.Min(i => merged[i].Box.Top), Left: g.Min(i => merged[i].Box.Left), Right: g.Max(i => merged[i].Box.Right)))
                .OrderBy(b => b.Top).ToList();
            var ordered = new List<int>();
            for (int k = 0; k < blocks.Count;)
            {
                var first = merged[blocks[k].Lines[0]].Box;
                int j = k + 1;
                while (j < blocks.Count && blocks[j].Top < first.Top + first.Height * 0.6f) j++;
                var row = blocks.GetRange(k, j - k);
                foreach (var b in rtlPage ? row.OrderByDescending(b => b.Right) : row.OrderBy(b => b.Left)) ordered.AddRange(b.Lines);
                k = j;
            }
            var words = new List<OcrWord>();
            for (int n = 0; n < ordered.Count; n++)
            {
                var line = merged[ordered[n]];
                bool rtl = IsRtl(string.Concat(line.Words.Select(w => w.Text)));
                foreach (var w in LogicalOrder(line.Words, rtl)) words.Add(new OcrWord(w.Text, w.Box, n, rtl, blockOf[ordered[n]]));
            }
            return words;
        }

        [ComImport]
        [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private unsafe interface IMemoryBufferByteAccess
        {
            void GetBuffer(out byte* data, out uint capacity);
        }

        private static unsafe void DrawScaledPixels(Drawing.Bitmap bitmap, SoftwareBitmap target)
        {
            using var buffer = target.LockBuffer(BitmapBufferAccessMode.Write);
            using var reference = buffer.CreateReference();
            var plane = buffer.GetPlaneDescription(0);
            reference.As<IMemoryBufferByteAccess>().GetBuffer(out byte* data, out uint capacity);
            if (data == null || plane.StartIndex < 0 || plane.Stride < plane.Width * 4
                || (long)plane.StartIndex + (long)plane.Stride * plane.Height > capacity)
                throw new InvalidOperationException("The OCR bitmap buffer has an unexpected layout.");

            using var scaled = new Drawing.Bitmap(plane.Width, plane.Height, plane.Stride,
                PixelFormat.Format32bppArgb, (IntPtr)(data + plane.StartIndex));
            using var graphics = Drawing.Graphics.FromImage(scaled);
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            graphics.DrawImage(bitmap, 0, 0, plane.Width, plane.Height);
        }

        /// <summary>
        /// Union-find over lines: two lines share a block when they overlap horizontally and the
        /// vertical gap between them is under about one line height.
        /// </summary>
        private static int[] Blocks(List<OcrLine> lines)
        {
            var parent = Enumerable.Range(0, lines.Count).ToArray();
            int Find(int x) => parent[x] == x ? x : parent[x] = Find(parent[x]);
            for (int a = 0; a < lines.Count; a++)
                for (int b = a + 1; b < lines.Count; b++)
                {
                    var A = lines[a].Box; var B = lines[b].Box;
                    float h = Math.Max(A.Height, B.Height);
                    float gap = Math.Max(A.Top, B.Top) - Math.Min(A.Bottom, B.Bottom);
                    float overlapX = Math.Min(A.Right, B.Right) - Math.Max(A.Left, B.Left);
                    bool similarSize = Math.Min(A.Height, B.Height) / h > 0.55f;
                    if (gap < h * 1.1f && gap > -h * 0.5f && overlapX > Math.Min(A.Width, B.Width) * 0.3f && similarSize)
                        parent[Find(a)] = Find(b);
                }
            return Enumerable.Range(0, lines.Count).Select(Find).ToArray();
        }

        /// <summary>
        /// Reading (logical) order of a line's words. The line runs in its main direction, but an
        /// embedded run in the other direction (English inside Arabic, or Arabic inside English)
        /// reads in its own direction, as the bidi algorithm laid it out on screen.
        /// </summary>
        public static List<(string Text, Drawing.RectangleF Box)> LogicalOrder(IEnumerable<(string Text, Drawing.RectangleF Box)> lineWords, bool rtl)
        {
            var visual = (rtl ? lineWords.OrderByDescending(w => w.Box.X) : lineWords.OrderBy(w => w.Box.X)).ToList();
            // Strong direction per word: +1 RTL letters, -1 Latin letters, 0 neutral (digits, punctuation).
            var dir = visual.Select(w => HasRtlLetters(w.Text) ? 1 : w.Text.Any(char.IsLetter) ? -1 : 0).ToArray();
            int main = rtl ? 1 : -1;
            // Neutrals between two opposite-direction words join them; otherwise they follow the line.
            for (int i = 0; i < dir.Length; i++)
            {
                if (dir[i] != 0) continue;
                int j = i; while (j < dir.Length && dir[j] == 0) j++;
                int before = i > 0 ? dir[i - 1] : main, after = j < dir.Length ? dir[j] : main;
                for (int k = i; k < j; k++) dir[k] = before == after ? before : main;
            }
            var result = new List<(string, Drawing.RectangleF)>();
            for (int i = 0; i < visual.Count;)
            {
                int j = i; while (j < visual.Count && dir[j] == dir[i]) j++;
                var run = visual.GetRange(i, j - i);
                if (dir[i] != main) run.Reverse();
                result.AddRange(run);
                i = j;
            }
            return result;
        }

        private static IEnumerable<OcrLine> SplitAtGaps(OcrLine line)
        {
            var ws = line.Words.OrderBy(w => w.Box.X).ToList();
            var hs = ws.Select(w => w.Box.Height).OrderBy(h => h).ToList();
            float h = hs[hs.Count / 2];
            var part = new List<(string Text, Drawing.RectangleF Box)> { ws[0] };
            for (int i = 1; i < ws.Count; i++)
            {
                if (ws[i].Box.Left - ws[i - 1].Box.Right > h * 1.6f)
                {
                    yield return new OcrLine(part, part.Select(w => w.Box).Aggregate(Drawing.RectangleF.Union), line.Latin);
                    part = new List<(string Text, Drawing.RectangleF Box)>();
                }
                part.Add(ws[i]);
            }
            yield return new OcrLine(part, part.Select(w => w.Box).Aggregate(Drawing.RectangleF.Union), line.Latin);
        }

        /// <summary>
        /// In a line read by a non-Latin engine, runs of words with no Arabic/Hebrew letters (an English
        /// name inside Arabic text) come back garbled; use the Latin engine's words at that spot instead.
        /// </summary>
        private static List<(string Text, Drawing.RectangleF Box)> RestoreLatin(List<(string Text, Drawing.RectangleF Box)> words, List<(string Text, Drawing.RectangleF Box)> latin)
        {
            if (latin.Count == 0 || !words.Any(w => HasRtlLetters(w.Text))) return words;
            // Garbled Latin read as Arabic tends to be one long word stretched with tatweels (ـ).
            static bool Arabic(string s) => HasRtlLetters(s) && !s.Contains('\u0640') && s.Count(char.IsLetter) <= 13;
            var visual = words.OrderBy(w => w.Box.X).ToList();
            var result = new List<(string Text, Drawing.RectangleF Box)>();
            for (int i = 0; i < visual.Count;)
            {
                if (Arabic(visual[i].Text)) { result.Add(visual[i]); i++; continue; }
                int j = i; while (j < visual.Count && !Arabic(visual[j].Text)) j++;
                var span = visual.Skip(i).Take(j - i).Select(w => w.Box).Aggregate(Drawing.RectangleF.Union);
                var sub = latin.Where(l =>
                {
                    float cx = l.Box.X + l.Box.Width / 2, cy = l.Box.Y + l.Box.Height / 2;
                    return cx >= span.Left - span.Height * 0.3f && cx <= span.Right + span.Height * 0.3f && cy >= span.Top && cy <= span.Bottom
                        && l.Text.Any(c => c >= 'A' && c <= 'z');
                }).ToList();
                // Only when the Latin engine really saw Latin words here (not stray digits / punctuation).
                result.AddRange(sub.Count > 0 ? sub : visual.Skip(i).Take(j - i));
                i = j;
            }
            return result;
        }

        private static bool HasRtlLetters(string s) => s.Any(c => (c >= '֐' && c <= 'ࣿ') || (c >= 'יִ' && c <= 'ﻼ'));

        public static IReadOnlyList<string> InstalledLanguages() =>
            OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();

        private static float Overlap(Drawing.RectangleF a, Drawing.RectangleF b)
        {
            var i = Drawing.RectangleF.Intersect(a, b);
            if (i.IsEmpty) return 0;
            return i.Width * i.Height / Math.Min(a.Width * a.Height, b.Width * b.Height);
        }

        private static bool IsLatinLanguage(string tag) =>
            !new[] { "ar", "fa", "ur", "he", "zh", "ja", "ko", "ru", "uk", "bg", "sr", "el", "hi", "th" }.Contains(tag.Split('-')[0]);

        private static bool HasNonLatinLetters(string s) => s.Any(c => char.IsLetter(c) && c > 'ɏ');

        /// <summary>True when most letters are Arabic or Hebrew, so the line reads right to left.</summary>
        public static bool IsRtl(string s)
        {
            int rtl = s.Count(c => (c >= '֐' && c <= 'ࣿ') || (c >= 'יִ' && c <= '﻿'));
            int letters = s.Count(char.IsLetter);
            return letters > 0 && rtl * 2 > letters;
        }
    }
}
