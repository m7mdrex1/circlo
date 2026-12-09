using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using Drawing = System.Drawing;

namespace Circlo
{
    /// <summary>
    /// Headless selection tests: Circlo.exe --select-test suite.json outDir
    /// OCRs each image, replays gestures through <see cref="SelectionModel"/> (the same code the
    /// overlay uses) and checks the selected text. Writes results.txt and one PNG per case with the
    /// highlight bars, handles and drag path drawn on it.
    ///
    /// suite: { "images": [ { "image": "a.png", "cases": [ { "name": "...", "ops": [...], "expect": "...",
    ///          "contains": [..], "notContains": [..], "startHandle": "left|right" } ] } ] }
    /// ops:   {"press": P, "clicks": 3} | {"drag": [P, ...]} | {"handle": "start|end", "drag": [P, ...]}
    ///        | {"lasso": [P, ...]} | {"selectAll": true}
    /// P:     [x, y] in image pixels, or {"word": "text", "n": 0, "at": "c|l|r|t|b", "dx": 0, "dy": 0}
    /// </summary>
    internal static class SelectTest
    {
        public static int Run(string suitePath, string outDir)
        {
            Directory.CreateDirectory(outDir);
            using var doc = JsonDocument.Parse(File.ReadAllText(suitePath), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var log = new List<string>();
            int pass = 0, fail = 0, missing = 0;
            string baseDir = Path.GetDirectoryName(Path.GetFullPath(suitePath));
            foreach (var img in doc.RootElement.GetProperty("images").EnumerateArray())
            {
                string path = Path.Combine(baseDir, img.GetProperty("image").GetString());
                if (!File.Exists(path))
                {
                    int count = img.GetProperty("cases").GetArrayLength();
                    missing += count;
                    log.Add($"MISSING  {Path.GetFileName(path)} ({count} cases)");
                    continue;
                }
                using var bmp = new Drawing.Bitmap(path);
                var words = Ocr.WordsAsync(bmp).GetAwaiter().GetResult();
                var rects = words.Select(w => new Rect(w.Bounds.X, w.Bounds.Y, w.Bounds.Width, w.Bounds.Height)).ToArray();
                string stem = Path.GetFileNameWithoutExtension(path);
                File.WriteAllLines(Path.Combine(outDir, stem + ".ocr.txt"),
                    words.Select((w, i) => $"{i}\tb{w.Block}\tl{w.Line}\t{(w.Rtl ? "rtl" : "ltr")}\t{w.Bounds.X:0},{w.Bounds.Y:0},{w.Bounds.Width:0},{w.Bounds.Height:0}\t{w.Text}"));
                log.Add($"=== {stem}: {words.Count} words, {words.Select(w => w.Line).Distinct().Count()} lines, {words.Select(w => w.Block).Distinct().Count()} blocks");

                foreach (var c in img.GetProperty("cases").EnumerateArray())
                {
                    string name = c.GetProperty("name").GetString();
                    var model = new SelectionModel(words, rects);
                    var path2 = new List<Point>();
                    string error = null;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int moves = 0;
                    try
                    {
                        if (c.TryGetProperty("region", out var reg))
                        {
                            var a = reg.EnumerateArray().Select(e => e.GetDouble()).ToArray();
                            model.Region = new Rect(a[0], a[1], a[2], a[3]);
                        }
                        foreach (var op in c.GetProperty("ops").EnumerateArray())
                        {
                            if (op.TryGetProperty("press", out var pr))
                            {
                                var p = Pt(pr, words, rects); path2.Add(p);
                                int hit = model.WordAt(p);
                                int clicks = op.TryGetProperty("clicks", out var cl) ? cl.GetInt32() : 1;
                                if (hit >= 0 && model.Selectable(hit)) { if (clicks >= 3) model.SelectBlock(hit); else model.Press(hit); }
                                else model.Clear();
                            }
                            if (op.TryGetProperty("handle", out var h))
                            {
                                var (hs, he) = model.Handles();
                                path2.Add(h.GetString() == "start" ? hs : he);
                                model.GrabHandle(h.GetString() == "start");
                            }
                            if (op.TryGetProperty("drag", out var dr))
                            {
                                var pts = dr.EnumerateArray().Select(e => Pt(e, words, rects)).ToList();
                                // Interpolate like real mouse moves so intermediate positions are exercised too.
                                var from = path2.Count > 0 ? path2[^1] : pts[0];
                                foreach (var q in pts)
                                {
                                    for (int k = 1; k <= 8; k++) { var m = from + (q - from) * (k / 8.0); model.DragTo(m); moves++; }
                                    path2.Add(q); from = q;
                                }
                            }
                            if (op.TryGetProperty("lasso", out var la))
                            {
                                var poly = la.EnumerateArray().Select(e => Pt(e, words, rects)).ToList();
                                path2.AddRange(poly);
                                var b = new Rect(new Point(poly.Min(q => q.X), poly.Min(q => q.Y)), new Point(poly.Max(q => q.X), poly.Max(q => q.Y)));
                                b.Inflate(8, 8);
                                model.Region = b;
                                model.SelectWords(Enumerable.Range(0, rects.Length).Where(i => Inside(poly, new Point(rects[i].X + rects[i].Width / 2, rects[i].Y + rects[i].Height / 2))));
                            }
                            if (op.TryGetProperty("selectAll", out _)) model.SelectAll();
                        }
                    }
                    catch (Exception ex) { error = ex.Message; }
                    sw.Stop();

                    string got = model.Text().Replace("\r\n", "\n");
                    var problems = new List<string>();
                    if (error != null) problems.Add("error: " + error);
                    if (c.TryGetProperty("expect", out var ex2) && Norm(ex2.GetString()) != Norm(got)) problems.Add($"expected [{ex2.GetString().Replace("\n", "⏎")}]");
                    if (c.TryGetProperty("contains", out var con))
                        foreach (var s in con.EnumerateArray()) if (!Norm(got).Contains(Norm(s.GetString()))) problems.Add($"missing [{s.GetString()}]");
                    if (c.TryGetProperty("notContains", out var nc))
                        foreach (var s in nc.EnumerateArray()) if (Norm(got).Contains(Norm(s.GetString()))) problems.Add($"unexpected [{s.GetString()}]");
                    if (c.TryGetProperty("lines", out var ln) && got.Split('\n').Length != ln.GetInt32()) problems.Add($"lines {got.Split('\n').Length} != {ln.GetInt32()}");
                    if (c.TryGetProperty("startHandle", out var sh) && model.HasSelection)
                    {
                        var s0 = rects[model.Start]; var (hs, _) = model.Handles();
                        string side = Math.Abs(hs.X - s0.Right) < Math.Abs(hs.X - s0.Left) ? "right" : "left";
                        if (side != sh.GetString()) problems.Add($"start handle on {side}");
                    }
                    if (moves > 0 && sw.Elapsed.TotalMilliseconds / moves > 4) problems.Add($"slow: {sw.Elapsed.TotalMilliseconds / moves:0.0} ms/move");
                    bool ok = problems.Count == 0;
                    if (ok) pass++; else fail++;
                    log.Add($"{(ok ? "PASS" : "FAIL")}  {stem} / {name}: [{got.Replace("\n", "⏎")}]" + (moves > 0 ? $" ({sw.Elapsed.TotalMilliseconds / moves:0.00} ms/move)" : "") + (ok ? "" : "  <- " + string.Join("; ", problems)));
                    Render(bmp, model, path2, Path.Combine(outDir, $"{stem}__{Safe(name)}.png"));
                }
            }
            log.Add($"--- {pass} passed, {fail} failed, {missing} blocked by missing fixtures");
            File.WriteAllLines(Path.Combine(outDir, "results.txt"), log);
            foreach (var l in log) Console.WriteLine(l);
            return fail > 0 ? 1 : missing > 0 ? 2 : 0;
        }

        private static string Norm(string s) => string.Join(" ", (s ?? "").Replace("\r\n", "\n").Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace(" \n", "\n").Replace("\n ", "\n");

        private static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

        private static Point Pt(JsonElement e, IReadOnlyList<OcrWord> words, Rect[] rects)
        {
            if (e.ValueKind == JsonValueKind.Array) { var a = e.EnumerateArray().Select(v => v.GetDouble()).ToArray(); return new Point(a[0], a[1]); }
            string text = e.GetProperty("word").GetString();
            int n = e.TryGetProperty("n", out var nn) ? nn.GetInt32() : 0;
            var idx = Enumerable.Range(0, words.Count).Where(i => words[i].Text == text).ToList();
            if (idx.Count == 0) idx = Enumerable.Range(0, words.Count).Where(i => words[i].Text.Contains(text)).ToList();
            if (idx.Count <= n) throw new Exception($"word '{text}' #{n} not found");
            var r = rects[idx[n]];
            string at = e.TryGetProperty("at", out var a2) ? a2.GetString() : "c";
            var p = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            if (at.Contains('l')) p.X = r.Left + 1; if (at.Contains('r')) p.X = r.Right - 1;
            if (at.Contains('t')) p.Y = r.Top + 1; if (at.Contains('b')) p.Y = r.Bottom - 1;
            if (e.TryGetProperty("dx", out var dx)) p.X += dx.GetDouble();
            if (e.TryGetProperty("dy", out var dy)) p.Y += dy.GetDouble();
            return p;
        }

        private static bool Inside(List<Point> poly, Point p)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) c = !c;
            return c;
        }

        private static void Render(Drawing.Bitmap src, SelectionModel m, List<Point> path, string file)
        {
            using var bmp = new Drawing.Bitmap(src.Width, src.Height);
            using var g = Drawing.Graphics.FromImage(bmp);
            g.DrawImage(src, 0, 0, src.Width, src.Height);
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (m.Region is Rect reg) g.DrawRectangle(new Drawing.Pen(Drawing.Color.Orange, 2), (float)reg.X, (float)reg.Y, (float)reg.Width, (float)reg.Height);
            using var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(110, 66, 133, 244));
            foreach (var b in m.Bars()) g.FillRectangle(fill, (float)b.X - 2, (float)b.Y - 2, (float)b.Width + 4, (float)b.Height + 4);
            if (m.HasSelection)
            {
                var (hs, he) = m.Handles();
                g.FillEllipse(Drawing.Brushes.Green, (float)hs.X - 7, (float)hs.Y + 2, 14, 14);   // start = green
                g.FillEllipse(Drawing.Brushes.Blue, (float)he.X - 7, (float)he.Y + 2, 14, 14);    // end = blue
            }
            if (path.Count > 1) g.DrawLines(new Drawing.Pen(Drawing.Color.Red, 2), path.Select(q => new Drawing.PointF((float)q.X, (float)q.Y)).ToArray());
            foreach (var q in path) g.FillEllipse(Drawing.Brushes.Red, (float)q.X - 3, (float)q.Y - 3, 6, 6);
            bmp.Save(file, Drawing.Imaging.ImageFormat.Png);
        }
    }
}
