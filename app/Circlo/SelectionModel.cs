using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Circlo
{
    /// <summary>
    /// Phone-style text selection over OCR words, independent of any UI so it can be tested headless.
    /// Words are in reading order (block by block, line by line, each line in its own direction) and
    /// <see cref="Rects"/> holds their boxes in whatever coordinate space the pointer uses.
    /// </summary>
    public sealed class SelectionModel
    {
        public IReadOnlyList<OcrWord> Words { get; }
        public Rect[] Rects { get; }
        /// <summary>The circled box; when set only words centred inside it can be selected.</summary>
        public Rect? Region { get; set; }

        public int Anchor { get; private set; } = -1;
        /// <summary>Selected word indices in copy order.</summary>
        public List<int> Order { get; private set; } = new List<int>();
        public int Start => Order.Count > 0 ? Order[0] : -1;
        public int End => Order.Count > 0 ? Order[^1] : -1;
        public bool HasSelection => Order.Count > 0;

        // Character-level ends: the selection starts at character StartChar of the Start word and
        // ends before character EndChar of the End word (null = the whole word). The moving end
        // follows the pointer letter by letter, which is what makes dragging feel smooth.
        public int StartChar { get; private set; }
        public int? EndChar { get; private set; }
        private int _lastLine = -1;      // line the drag is on, kept with some hysteresis
        private int? _fixedChar;         // boundary of the end that stays put while a handle is dragged
        private bool _fixedIsEnd;

        // Per block: its word range [first, last] (words of a block are contiguous) and line list.
        private readonly Dictionary<int, (int First, int Last)> _blockRange = new Dictionary<int, (int, int)>();
        private readonly Dictionary<int, List<int>> _lineWords = new Dictionary<int, List<int>>();

        public SelectionModel(IReadOnlyList<OcrWord> words, Rect[] rects)
        {
            Words = words; Rects = rects;
            for (int i = 0; i < words.Count; i++)
                _blockRange[words[i].Block] = _blockRange.TryGetValue(words[i].Block, out var r) ? (Math.Min(r.First, i), Math.Max(r.Last, i)) : (i, i);
            for (int i = 0; i < words.Count; i++)
            {
                if (!_lineWords.TryGetValue(words[i].Line, out var l)) _lineWords[words[i].Line] = l = new List<int>();
                l.Add(i);
            }
            foreach (var l in _lineWords.Values) l.Sort((x, y) => rects[x].X.CompareTo(rects[y].X));
        }

        private static Point Centre(Rect r) => new Point(r.X + r.Width / 2, r.Y + r.Height / 2);

        public bool Selectable(int i) => !(Region is Rect r) || r.Contains(Centre(Rects[i]));

        /// <summary>The word under the pointer (with a few px of slack), the closest one when boxes overlap.</summary>
        public int WordAt(Point p, double slack = 3)
        {
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < Rects.Length; i++)
            {
                var r = Rects[i]; r.Inflate(slack, slack);
                if (!r.Contains(p)) continue;
                double d = (Centre(Rects[i]) - p).LengthSquared;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Word for a press: a word under the pointer, or (more forgiving) the nearest word on a line
        /// whose band the pointer is inside, so pressing in the gap between words or just beside a
        /// line still starts a selection instead of a circle.
        /// </summary>
        public int PressTarget(Point p)
        {
            int hit = WordAt(p, 4);
            if (hit >= 0) return Selectable(hit) ? hit : -1;
            int best = -1; double bestDx = double.MaxValue;
            foreach (var line in _lineWords.Values)
            {
                var band = LineBand(line);
                double gap = band.Height * 0.8;
                if (p.Y < band.Top - 2 || p.Y > band.Bottom + 2 || p.X < band.Left - gap || p.X > band.Right + gap) continue;
                foreach (int i in line)
                {
                    if (!Selectable(i)) continue;
                    var r = Rects[i];
                    double dx = p.X < r.Left ? r.Left - p.X : p.X > r.Right ? p.X - r.Right : 0;
                    if (dx < bestDx) { bestDx = dx; best = i; }
                }
            }
            return best;
        }

        /// <summary>The full height and extent of a line (all its words), used for even highlight bars.</summary>
        private Rect LineBand(List<int> line)
        {
            var b = Rects[line[0]];
            foreach (int i in line) b.Union(Rects[i]);
            return b;
        }

        /// <summary>Which character boundary of word i the pointer is at (0..length), direction-aware.</summary>
        public int CharAt(int i, Point p)
        {
            var r = Rects[i]; int len = Math.Max(1, Words[i].Text.Length);
            if (p.Y > r.Bottom + r.Height * 0.5) return len;   // below the word's line: its end
            if (p.Y < r.Top - r.Height * 0.5) return 0;         // above: its start
            double f = Math.Clamp((p.X - r.Left) / Math.Max(1, r.Width), 0, 1);
            if (Words[i].Rtl) f = 1 - f;
            return (int)Math.Round(f * len);
        }

        /// <summary>X of character boundary k inside word i.</summary>
        private double CharX(int i, int k)
        {
            var r = Rects[i]; int len = Math.Max(1, Words[i].Text.Length);
            double f = Math.Clamp((double)k / len, 0, 1);
            return Words[i].Rtl ? r.Right - f * r.Width : r.Left + f * r.Width;
        }

        private IEnumerable<int> BlockWords(int block) =>
            _blockRange.TryGetValue(block, out var r) ? Enumerable.Range(r.First, r.Last - r.First + 1).Where(Selectable) : Enumerable.Empty<int>();

        private Rect BlockBox(int block)
        {
            var ws = BlockWords(block).ToList();
            if (ws.Count == 0) return Rect.Empty;
            var b = Rects[ws[0]];
            foreach (int i in ws) b.Union(Rects[i]);
            return b;
        }

        private double LineHeight(int block)
        {
            var hs = BlockWords(block).Select(i => Rects[i].Height).OrderBy(h => h).ToList();
            return hs.Count == 0 ? 10 : hs[hs.Count / 2];
        }

        /// <summary>
        /// The word a dragged endpoint lands on. Over a word: that word. In empty space the
        /// endpoint stays in the anchor's block (paragraph / column / cell) unless the pointer is
        /// inside another block's area, so margins and gutters never jump to unrelated text.
        /// Within a block it picks the nearest line, then the nearest word along that line;
        /// above the block means its first word, below it means its last word (as on a phone).
        /// </summary>
        public int Target(Point p)
        {
            int hit = WordAt(p);
            if (hit >= 0 && Selectable(hit)) return hit;

            int block = -1;
            int anchorBlock = Anchor >= 0 ? Words[Anchor].Block : -1;
            if (anchorBlock >= 0 && Inflated(anchorBlock).Contains(p)) block = anchorBlock;
            else
            {
                double bestArea = double.MaxValue;
                foreach (int b in _blockRange.Keys)
                {
                    var box = Inflated(b);
                    if (box.IsEmpty || !box.Contains(p)) continue;
                    double area = box.Width * box.Height; // innermost block wins (a cell inside a big block)
                    if (area < bestArea) { bestArea = area; block = b; }
                }
            }
            if (block < 0) block = anchorBlock;
            if (block < 0)
            {
                // No anchor (should not happen while dragging): plain nearest selectable word.
                int best = -1; double bestD = double.MaxValue;
                for (int i = 0; i < Rects.Length; i++)
                    if (Selectable(i) && Dist(Rects[i], p) is var d && d < bestD) { bestD = d; best = i; }
                return best;
            }
            return NearestInBlock(block, p);
        }

        private Rect Inflated(int block)
        {
            var b = BlockBox(block);
            if (b.IsEmpty) return b;
            double h = LineHeight(block);
            b.Inflate(h * 0.6, h * 0.6);
            return b;
        }

        private static double Dist(Rect r, Point p) =>
            Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right)) + 3 * Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));

        private int NearestInBlock(int block, Point p)
        {
            var ws = BlockWords(block).ToList();
            if (ws.Count == 0) return Anchor;
            var lines = ws.GroupBy(i => Words[i].Line).OrderBy(g => g.Min(i => Rects[i].Top)).ToList();
            var box = BlockBox(block);
            if (p.Y < box.Top) return ws.Min();   // above the block: its start
            if (p.Y > box.Bottom) return ws.Max(); // below the block: its end
            IGrouping<int, int> line = null; double bestDy = double.MaxValue;
            foreach (var l in lines)
            {
                double top = l.Min(i => Rects[i].Top), bottom = l.Max(i => Rects[i].Bottom);
                double dy = p.Y < top ? top - p.Y : p.Y > bottom ? p.Y - bottom : 0;
                // Hysteresis: stay on the current line until the pointer is clearly past it, so the
                // selection doesn't flicker between two lines while the pointer sits in the gap.
                if (l.Key == _lastLine) dy = Math.Max(0, dy - (bottom - top) * 0.45);
                if (dy < bestDy) { bestDy = dy; line = l; }
            }
            _lastLine = line.Key;
            int best = line.First(); double bestDx = double.MaxValue;
            foreach (int i in line)
            {
                var r = Rects[i];
                double dx = p.X < r.Left ? r.Left - p.X : p.X > r.Right ? p.X - r.Right : 0;
                if (dx < bestDx) { bestDx = dx; best = i; }
            }
            return best;
        }

        // ================= changing the selection =================

        /// <summary>Press on a word: it becomes the anchor and the selection (like a phone's long-press).</summary>
        public void Press(int word) { Anchor = word; _lastLine = Words[word].Line; Select(word, word); ResetChars(); }

        private void ResetChars() { StartChar = 0; EndChar = null; }

        /// <summary>Grab a handle: the opposite end becomes the fixed anchor.</summary>
        public void GrabHandle(bool start)
        {
            if (!HasSelection) return;
            // The opposite end stays put, including its partial-word boundary.
            _fixedIsEnd = start;
            _fixedChar = start ? EndChar : StartChar;
            _lastLine = Words[start ? Start : End].Line;
            Anchor = start ? End : Start;
        }

        /// <summary>Drag the free end (from a press or a handle) to the pointer. Returns true when the selection changed.</summary>
        public bool DragTo(Point p)
        {
            if (Anchor < 0) return false;
            int t = Target(p);
            if (t < 0) return false;
            var before = Order; int bs = StartChar; int? be = EndChar;
            Select(Anchor, t);
            ResetChars();
            if (Order.Count > 0 && Start != End)
            {
                // Phone-style granularity: once the pointer is a little way into a word the whole word
                // is taken; only near the word's leading edge does the end follow single letters.
                int k = CharAt(t, p), len = Math.Max(1, Words[t].Text.Length);
                // Pointer in a margin or another line (not over the word itself): whole word.
                var tr = Rects[t];
                if (p.X < tr.Left || p.X > tr.Right || p.Y < tr.Top - tr.Height * 0.5 || p.Y > tr.Bottom + tr.Height * 0.5) k = t == End ? len : 0;
                bool held = _fixedChar.HasValue || _fixedIsEnd;
                if (t == End)
                {
                    EndChar = k >= len * 0.4 ? null : Math.Max(1, k);
                    if (held && Anchor == Start) StartChar = _fixedChar ?? 0;
                }
                else if (t == Start)
                {
                    StartChar = k <= len * 0.6 ? 0 : Math.Min(k, len - 1);
                    if (held && Anchor == End) EndChar = _fixedChar;
                }
            }
            return !before.SequenceEqual(Order) || bs != StartChar || be != EndChar;
        }

        /// <summary>The whole block (paragraph, cell) containing a word.</summary>
        public void SelectBlock(int word)
        {
            Anchor = word; ResetChars();
            SetOrder(BlockWords(Words[word].Block));
        }

        public void SelectAll() { ResetChars(); SetOrder(Enumerable.Range(0, Words.Count).Where(Selectable)); }

        /// <summary>Arbitrary words (e.g. those inside a lasso); copy order is reading order.</summary>
        public void SelectWords(IEnumerable<int> indices)
        {
            SetOrder(indices.Where(Selectable).Distinct().OrderBy(i => i));
            Anchor = Start; ResetChars();
        }

        public void Clear() { Anchor = -1; Order = new List<int>(); ResetChars(); Release(); _lastLine = -1; }

        /// <summary>Ends a drag: forget which handle was held.</summary>
        public void Release() { _fixedChar = null; _fixedIsEnd = false; }

        private void SetOrder(IEnumerable<int> ordered) => Order = ordered.Where(Selectable).Distinct().ToList();

        /// <summary>
        /// Selects from word a to word b inclusive. In one block: the reading-order range between them
        /// (multi-line, RTL-aware). Across blocks: the end of the earlier block from its endpoint, the
        /// start of the later block up to its endpoint, and any whole blocks lying between the two
        /// endpoints on screen; nothing outside what the drag spans.
        /// </summary>
        public void Select(int a, int b)
        {
            int ba = Words[a].Block, bb = Words[b].Block;
            if (ba == bb) { SetOrder(Enumerable.Range(Math.Min(a, b), Math.Abs(a - b) + 1)); return; }

            Rect boxA = BlockBox(ba), boxB = BlockBox(bb);
            bool aFirst;
            double overlapY = Math.Min(Rects[a].Bottom, Rects[b].Bottom) - Math.Max(Rects[a].Top, Rects[b].Top);
            if (overlapY > Math.Min(Rects[a].Height, Rects[b].Height) * 0.5)
            {
                // Same visual row (tabs, table cells, buttons): order by x in the row's direction.
                bool rtl = Words[a].Rtl && Words[b].Rtl;
                aFirst = rtl ? Rects[a].X > Rects[b].X : Rects[a].X < Rects[b].X;
            }
            else aFirst = Rects[a].Top < Rects[b].Top;
            int f = aFirst ? a : b, s = aFirst ? b : a;
            int bf = Words[f].Block, bs = Words[s].Block;

            // Blocks in between. Same row (tabs, cells): those inside the span of the two words.
            // Different rows: every block lying vertically between the two endpoints' lines that
            // overlaps the column formed by the start and end blocks. Using only the endpoint words'
            // span missed short lines in lists that mix Arabic (right-aligned ends) and English
            // (left-aligned ends), whose word span is a narrow strip.
            bool sameRow = overlapY > Math.Min(Rects[a].Height, Rects[b].Height) * 0.5;
            var span = Rect.Union(Rects[f], Rects[s]);
            var col = Rect.Union(boxA, boxB);
            double fromY = Rects[f].Top + Rects[f].Height / 2, toY = Rects[s].Top + Rects[s].Height / 2;
            var middle = _blockRange.Keys.Where(k => k != bf && k != bs).Where(k =>
            {
                var box = BlockBox(k);
                if (box.IsEmpty) return false;
                if (sameRow) return span.Contains(Centre(box));
                double cy = box.Top + box.Height / 2;
                bool between = cy > fromY && cy < toY;
                bool inColumn = Math.Min(box.Right, col.Right) - Math.Max(box.Left, col.Left) > Math.Min(box.Width, col.Width) * 0.3;
                return between && inColumn;
            }).OrderBy(k => Math.Round(BlockBox(k).Top / 8)).ThenBy(k => BlockBox(k).Left);

            var list = new List<int>();
            list.AddRange(Enumerable.Range(f, _blockRange[bf].Last - f + 1));
            foreach (int k in middle) list.AddRange(BlockWords(k));
            list.AddRange(Enumerable.Range(_blockRange[bs].First, s - _blockRange[bs].First + 1));
            SetOrder(list);
        }

        // ================= reading the selection =================

        /// <summary>Two words side by side on screen (vertical overlap over half the smaller height).</summary>
        private bool SameRow(int a, int b) =>
            Math.Min(Rects[a].Bottom, Rects[b].Bottom) - Math.Max(Rects[a].Top, Rects[b].Top) > Math.Min(Rects[a].Height, Rects[b].Height) * 0.5;

        /// <summary>
        /// Selected text in reading order: spaces between words, a tab between separate texts on the
        /// same row (table cells, tabs; pastes into a spreadsheet as columns), a newline between lines.
        /// </summary>
        public string Text()
        {
            var sb = new System.Text.StringBuilder();
            int prev = -1;
            foreach (int i in Order)
            {
                if (prev >= 0) sb.Append(Words[i].Line == Words[prev].Line ? " " : SameRow(i, prev) ? "\t" : Environment.NewLine);
                sb.Append(WordText(i));
                prev = i;
            }
            return sb.ToString();
        }

        /// <summary>Text of word i, trimmed to the character-level ends of the selection.</summary>
        private string WordText(int i)
        {
            string t = Words[i].Text;
            int from = i == Start ? Math.Clamp(StartChar, 0, t.Length) : 0;
            int to = i == End && EndChar.HasValue ? Math.Clamp(EndChar.Value, 0, t.Length) : t.Length;
            return to > from ? t.Substring(from, to - from) : "";
        }

        /// <summary>
        /// Rect of selected word i: trimmed to the character ends and stretched to its line's full
        /// height, so bars are even and don't jump with each word's ascenders/descenders.
        /// </summary>
        private Rect SelRect(int i)
        {
            var r = Rects[i];
            var band = LineBand(_lineWords[Words[i].Line]);
            double l = r.Left, rt = r.Right;
            if (i == Start && StartChar > 0) { double x = CharX(i, StartChar); if (Words[i].Rtl) rt = x; else l = x; }
            if (i == End && EndChar.HasValue) { double x = CharX(i, EndChar.Value); if (Words[i].Rtl) l = x; else rt = x; }
            if (rt < l) (l, rt) = (rt, l);
            return new Rect(l, band.Top, Math.Max(1, rt - l), band.Height);
        }

        /// <summary>
        /// Highlight bars: one per run of visually adjacent selected words on a line, so a bar never
        /// covers a word that is not selected (mixed-direction lines can select non-adjacent runs).
        /// </summary>
        public List<Rect> Bars()
        {
            var bars = new List<Rect>();
            var sel = new HashSet<int>(Order);
            foreach (var line in Order.Select(i => Words[i].Line).Distinct())
            {
                var lineWords = _lineWords[line];
                Rect? cur = null;
                foreach (int i in lineWords)
                {
                    if (sel.Contains(i)) { var r = SelRect(i); if (cur is Rect c) { c.Union(r); cur = c; } else cur = r; }
                    else if (cur is Rect c) { bars.Add(c); cur = null; }
                }
                if (cur is Rect last) bars.Add(last);
            }
            // Close the vertical gaps between consecutive selected lines that sit under each other,
            // so a multi-line selection reads as one continuous highlight, like a text editor.
            var sorted = bars.OrderBy(b => b.Top).ToList();
            for (int a = 0; a < sorted.Count; a++)
                for (int b = a + 1; b < sorted.Count; b++)
                {
                    Rect A = sorted[a], B = sorted[b];
                    double gap = B.Top - A.Bottom, h = Math.Min(A.Height, B.Height);
                    bool stacked = Math.Min(A.Right, B.Right) - Math.Max(A.Left, B.Left) > 0;
                    if (gap > 0 && gap < h * 1.2 && stacked)
                    {
                        double mid = A.Bottom + gap / 2;
                        sorted[a] = new Rect(A.Left, A.Top, A.Width, mid - A.Top);
                        sorted[b] = new Rect(B.Left, mid, B.Width, B.Bottom - mid);
                        break;
                    }
                }
            return sorted;
        }

        /// <summary>Handle positions (bottom of the line): start on the reading-start edge, end on the reading-end edge.</summary>
        public (Point Start, Point End) Handles()
        {
            // The outer edge of the selection on the first and last line, so in a mixed line
            // (English inside Arabic) the handle sits at the visual end of the highlight.
            Point Edge(int w, bool start)
            {
                var onLine = Order.Where(i => Words[i].Line == Words[w].Line).Select(SelRect).ToList();
                bool right = Words[w].Rtl == start;
                return new Point(right ? onLine.Max(r => r.Right) : onLine.Min(r => r.Left), onLine.Max(r => r.Bottom));
            }
            return (Edge(Start, true), Edge(End, false));
        }

        /// <summary>Bounding box of everything selected.</summary>
        public Rect Bounds()
        {
            var bars = Bars();
            if (bars.Count == 0) return Rect.Empty;
            var b = bars[0];
            foreach (var r in bars) b.Union(r);
            return b;
        }
    }
}

