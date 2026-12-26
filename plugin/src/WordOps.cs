// Wordの文書への操作。字の配置には手を出さず、文字・書体・段落の設定・枠の寸法だけを扱う。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace Kunten
{
    /// <summary>枠の指定。寸法はpt。</summary>
    public sealed class FrameSpec
    {
        public string Place = "箱";          // 箱（テキストボックス）・表（表1マス）・今（カーソルのある枠）
        public string Font = WordOps.Mincho;
        public double Size = 14, Pitch = 40;
        public int Chars = 12, Cols = 3;
        public bool BySize;                  // 真なら、枠の大きさを先に決めて文字サイズを合わせる
        public double H, W;                  // BySize のときの枠の大きさ
        public bool FitText;                 // 今の文章が全部入る最大の文字サイズにする
        public bool Break;                   // 1列の字数で改行を入れる
        public bool Border = true;
        public int Wrap = 4;                 // 4=上下に避ける 0=四角に避ける 3=避けない（前面）
        public bool TakeSelection;           // 選んでいる文章を枠へ移す
        public string Text;                  // 枠に入れる文章（取り込み）。枠の幅は、使った列の数に合わせて決める

        /// <summary>枠の大きさと文字サイズを決める。</summary>
        public void Resolve()
        {
            if (Chars < 1 || Cols < 1) throw new KuntenException("字数と列数は1以上にしてください。");
            if (BySize)
            {
                if (H < 20 || W < 20) throw new KuntenException("枠が小さすぎます。縦と横は8mm以上にしてください。");
                Size = Geometry.FitSize(H, W, Chars, Cols, Pitch);
            }
            else { H = Geometry.Height(Size, Chars); W = Geometry.Width(Size, Cols, Pitch); }
        }
    }

    /// <summary>カーソルがある枠（テキストボックスか表のマス）。</summary>
    public sealed class Holder
    {
        public dynamic Shape, Cell, Range;
        public double H, W;
        public string Name { get { return Shape != null ? "テキストボックス" : "表のマス"; } }
    }

    /// <summary>箱を出した漢字の控え。箱を出した後にカーソルが動いても、この字の仮名を直す。</summary>
    public sealed class Spot
    {
        public dynamic Range;                // 親字と、それに付く字
        public string Text;
        public KanaPart Kana;
    }

    public sealed class WordOps
    {
        public const string Mincho = "訓点UD明朝", Gothic = "訓点UDゴシック";
        const int Undefined = 9999999;
        const int TateBox = 4;      // テキストボックスの縦書き（VerticalFarEast）。6は回転した横書きなので違う
        public readonly dynamic App;
        public WordOps(object app) { App = app; }

        public static bool IsKunten(string font)
        {
            return font != null && (font.StartsWith("訓点UD") || font.StartsWith("Kunten UD"));
        }

        public static bool FontInstalled(string name)
        {
            try { using (var f = new FontFamily(name)) return f.Name == name || IsKunten(f.Name); } catch (ArgumentException) { return false; }
        }

        // ---- 元に戻す操作を1回分にまとめる ----
        public string Undoable(string name, Func<string> work)
        {
            if ((int)App.Documents.Count == 0) throw new KuntenException("文書を開いてから使ってください。");
            dynamic undo = App.UndoRecord;
            bool mine = !(bool)undo.IsRecordingCustomRecord;
            if (mine) undo.StartCustomRecord(name);
            try { return work(); } finally { if (mine) undo.EndCustomRecord(); }
        }

        // ---- 文字の挿入と変換 ----

        /// <summary>カーソルのある段落。文字の番号と文書上の位置が合うことを確かめて使う。</summary>
        sealed class Para
        {
            public dynamic Range; public string Text; public int Start, SelStart, SelEnd;
            public dynamic Part(int s, int e) { dynamic r = Range.Duplicate; r.SetRange(Start + s, Start + e); return r; }
        }

        Para Current()
        {
            dynamic sel = App.Selection, r = sel.Range;
            dynamic p = r.Paragraphs[1].Range;
            if ((int)sel.End > (int)p.End) { p = p.Duplicate; p.End = r.Paragraphs[r.Paragraphs.Count].Range.End; }
            var x = new Para { Range = p, Text = (string)p.Text ?? "", Start = (int)p.Start };
            x.SelStart = (int)sel.Start - x.Start; x.SelEnd = (int)sel.End - x.Start;
            return x;
        }

        void Check(Para p, int i, int length)
        {
            string got = (string)p.Part(i, i + length).Text;
            if (got != p.Text.Substring(i, length))
                throw new KuntenException("この段落にはページ番号や脚注などの特別な文字があり、位置を特定できませんでした。その文字を別の段落に分けてから使ってください。");
        }

        /// <summary>後ろから順に置き換える。変わらない部分の書式（下線など）は残る。</summary>
        void Apply(Para p, List<Edit> edits)
        {
            edits.Sort((a, b) => b.Start.CompareTo(a.Start));
            foreach (var e in edits) if (e.Length > 0) Check(p, e.Start, e.Length);
            foreach (var e in edits)
            {
                dynamic r = p.Part(e.Start, e.Start + e.Length);
                // 消すときも Delete は使わない。「スマート切り取り」の設定があると、空白の隣の改行まで一緒に消える
                if (e.Length > 0 || e.Text != "") r.Text = e.Text;
            }
        }

        Para Target(out Cluster c)
        {
            var p = Current();
            c = Rules.Find(p.Text, p.SelEnd);
            if (c == null) throw new KuntenException("カーソルのそばに漢字がありません。返り点を付ける漢字の後ろにカーソルを置いてください。");
            Check(p, c.Start, c.BodyEnd - c.Start);
            return p;
        }

        string One(Func<string, Cluster, Edit> f)
        {
            Cluster c;
            var p = Target(out c);
            var e = f(p.Text, c);
            Apply(p, new List<Edit> { e });
            int caret = p.Start + e.Caret(p.SelEnd);
            App.Selection.SetRange(caret, caret);
            return IsKunten((string)App.Selection.Font.NameFarEast) ? ""
                : "この場所は訓点フォントではないので、返り点が普通の大きさで出ます。タブの「明朝」か「ゴシック」を押すと正しい位置に並びます。";
        }

        public string Kaeri(string mark) { return Undoable("返り点", () => One((t, c) => Rules.SetKaeri(t, c, mark))); }
        public string Goufu() { return Undoable("合符", () => One(Rules.ToggleGoufu)); }

        public string Kana(bool okuri)
        {
            return Undoable(okuri ? "送り仮名" : "読み仮名", () =>
            {
                var p = Current();
                bool range = p.SelEnd > p.SelStart;
                var edits = okuri ? Rules.Okuri(p.Text, p.SelStart, p.SelEnd) : Rules.Yomi(p.Text, p.SelStart, p.SelEnd);
                if (edits.Count == 0) return "変える仮名がありません（「／」「＼」の後の仮名は、いつも送り仮名の形で出ます）。";
                int grow = 0;
                foreach (var e in edits) grow += e.Text.Length - e.Length;
                Apply(p, edits);
                if (range) App.Selection.SetRange(p.Start + p.SelStart, p.Start + p.SelEnd + grow);
                else { int at = p.Start + edits[0].Caret(p.SelEnd); App.Selection.SetRange(at, at); }
                return "";
            });
        }

        /// <summary>
        /// 仮名を読み取る。変更履歴で消した字は、文書の文字列には残っていて今の仮名と区別できないので、直せない形として扱う。
        /// </summary>
        static KanaPart ReadKana(Para p, Cluster c)
        {
            var k = Rules.ReadKana(p.Text, c);
            if (k.Problem != "") return k;
            foreach (dynamic v in p.Part(c.Start, c.End).Revisions) if ((int)v.Type == 2) { k.Problem = "変更履歴に、消した字が残っています"; break; }
            return k;
        }

        /// <summary>
        /// 1字の仮名を、読み y・送り o に付け替える（空なら消す）。返り点や句読点などには触れない。
        /// spot がなければカーソルのそばの字。here なら、カーソルを直した所の後ろへ移す。
        /// </summary>
        public string SetKana(Spot spot, string y, string o, bool here)
        {
            string bad = Rules.CleanKana(ref y, ref o);
            if (bad != "") throw new KuntenException(bad + "\n仮名は変えていません。");
            Para p; Cluster c;
            if (spot == null) p = Target(out c);
            else
            {
                string now;
                try { now = (string)spot.Range.Text ?? ""; } catch (System.Runtime.InteropServices.COMException) { now = ""; }
                if (now != spot.Text) throw new KuntenException("箱を出した後に文章が変わったので、仮名は変えていません。\nもう一度、漢字をクリックしてください。");
                dynamic pr = spot.Range.Paragraphs[1].Range;
                p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start };
                c = Rules.Scan(p.Text, (int)spot.Range.Start - p.Start);
            }
            Check(p, c.Start, c.End - c.Start);
            var k = ReadKana(p, c);
            if (k.Problem != "") throw new KuntenException(k.Problem + "。\nこの形は箱の欄では直せないので、変えていません。文字で直してください。");
            var edits = Rules.WriteKana(p.Text, c, y, o);
            if (edits.Count == 0) return "";
            string after = Edit.Apply(p.Text, edits);
            return Undoable("仮名", () =>
            {
                Apply(p, edits);
                if (here)
                {
                    int at = p.Start, last = -1;
                    foreach (var e in edits) { at += e.Text.Length - e.Length; last = Math.Max(last, e.Start + e.Length); }
                    App.Selection.SetRange(at + last, at + last);
                }
                var n = Rules.Scan(after, c.Start);
                if (!Rules.CanSplit(after, n)) return "";
                p.Range.Document.Repaginate();
                return Apart(p.Part(n.Start, n.Start), p.Part(n.End - 1, n.End - 1)) ? "仮名などの終わりが次の列に分かれました。「点検」で直せます。" : "";
            });
        }

        /// <summary>「：」「／」「＼」「＾」「＊」などを、カーソルの所に1字入れる。</summary>
        public string Symbol(string s)
        {
            return Undoable("訓点の記号", () => { App.Selection.TypeText(s); return ""; });
        }

        /// <summary>傍線（Wordの下線の「太線」）を付ける。付いていれば外す。</summary>
        public string Line()
        {
            return Undoable("傍線", () =>
            {
                dynamic sel = App.Selection;
                if ((int)sel.Start == (int)sel.End) throw new KuntenException("傍線を引く文字を選んでから押してください。");
                sel.Font.Underline = (int)sel.Font.Underline == 6 ? 0 : 6;
                return "";
            });
        }

        // ---- 書式 ----

        /// <summary>訓点フォント、左揃え、固定の行間を設定する。size が0なら今の文字サイズのまま。</summary>
        public void Format(dynamic r, string font, double size, double pitch)
        {
            dynamic f = r.Font;
            if (size <= 0) { size = (double)f.Size; if (size >= Undefined) size = (double)r.Characters[1].Font.Size; }
            f.Name = font; f.NameAscii = font; f.NameOther = font; f.NameFarEast = font;
            f.Size = (float)size; f.Scaling = 100; f.Spacing = 0f; f.Position = 0; f.Kerning = 0f; f.DisableCharacterSpaceGrid = true;
            dynamic p = r.ParagraphFormat;
            p.Alignment = 0;                         // 左揃え（縦書きでは上揃え）。両端揃えだと仮名が親字から離れる
            p.LineSpacingRule = 4; p.LineSpacing = (float)Geometry.Column(size, pitch);
            p.SpaceBeforeAuto = 0; p.SpaceAfterAuto = 0; p.SpaceBefore = 0f; p.SpaceAfter = 0f;
            p.DisableLineHeightGrid = -1; p.AutoAdjustRightIndent = 0;
        }

        const string FrameStyle = "訓点の枠";

        /// <summary>
        /// 枠の段落のスタイル。「同じスタイルの段落の間には間隔を入れない」を使うためだけにある。
        /// これで、先頭の列の前の間隔が、改行して作った段落の前には付かない。
        /// </summary>
        static void SetFrameStyle(dynamic r)
        {
            dynamic styles = r.Document.Styles, s;
            try
            {
                try { s = styles[FrameStyle]; }
                catch (System.Runtime.InteropServices.COMException)
                {
                    s = styles.Add(FrameStyle, 1);
                    s.BaseStyle = styles[-1]; s.NoSpaceBetweenParagraphsOfSameStyle = true; s.QuickStyle = false;
                }
                r.Style = FrameStyle;
            }
            catch (System.Runtime.InteropServices.COMException) { }       // 書式を保護した文書では作れない。間隔は先頭の段落だけに付ける
        }

        /// <summary>段落ごとに、頭を何字分下げてあるか。訓点の書式でない段落は0。</summary>
        static int[] Levels(dynamic r)
        {
            var a = new int[(int)r.Paragraphs.Count];
            if (!IsKunten((string)r.Characters[1].Font.NameFarEast)) return a;
            for (int i = 0; i < a.Length; i++)
            {
                dynamic p = r.Paragraphs[i + 1];
                if ((int)p.LineSpacingRule == 4) a[i] = Level((double)p.LeftIndent, SizeOf(p.Range));
            }
            return a;
        }
        /// <summary>枠の上の場所（TopRoom）は半字分なので、切り捨てると下げた字数だけが残る。</summary>
        static int Level(double left, double size) { return Math.Max(0, (int)Math.Floor(left / Geometry.Step(size) + .01)); }
        static double SizeOf(dynamic r) { double s = (double)r.Font.Size; return s < Undefined ? s : (double)r.Characters[1].Font.Size; }

        static void Room(dynamic r, double size, double pitch, int[] levels)
        {
            Room(r, size, pitch);
            for (int i = 0; i < levels.Length; i++) if (levels[i] > 0) r.Paragraphs[i + 1].LeftIndent = (float)(Geometry.TopRoom(size) + levels[i] * Geometry.Step(size));
        }

        /// <summary>設問記号や注番号が枠の端で切れないように、列の上と、先頭の列の右に場所を取る。</summary>
        static void Room(dynamic r, double size, double pitch)
        {
            dynamic p = r.ParagraphFormat;
            p.CharacterUnitFirstLineIndent = 0f; p.CharacterUnitLeftIndent = 0f; p.CharacterUnitRightIndent = 0f;
            p.FirstLineIndent = 0f; p.LeftIndent = (float)Geometry.TopRoom(size); p.RightIndent = 0f;
            dynamic style = p.Style;
            bool all = style != null && (string)style.NameLocal == FrameStyle;
            if (!all) p.SpaceBefore = 0f;
            (all ? p : r.Paragraphs[1].Format).SpaceBefore = (float)Geometry.SideRoom(size, pitch);
        }

        public string FormatSelection(string font)
        {
            NeedFont(font);
            return Undoable("訓点の書式", () =>
            {
                dynamic r = App.Selection.Range;
                if (!Vertical(r)) throw new KuntenException("ここは横書きです。訓点の文章は縦書きの枠の中に作ります。\nタブの「取り込み」か「枠を入れる」を使うか、枠の中にカーソルを置いて「枠に合わせる」を押してください。");
                if ((int)r.Start == (int)r.End) r = r.Paragraphs[1].Range;
                double pitch = 40;
                // もう訓点の書式なら、列の間隔の比は変えない
                if ((int)r.ParagraphFormat.LineSpacingRule == 4 && IsKunten((string)r.Font.NameFarEast) && (double)r.Font.Size < Undefined)
                    pitch = (double)r.ParagraphFormat.LineSpacing * 14 / (double)r.Font.Size;
                // 場所を取ってある枠の中なら、取り直す
                var h = Here();
                bool room = h != null && (double)h.Range.Paragraphs[1].LeftIndent > 0;
                int[] levels = room ? Levels(h.Range) : null;
                Format(r, font, 0, pitch);
                if (room) Room(h.Range, (double)h.Range.Characters[1].Font.Size, pitch, levels);
                return "";
            });
        }

        /// <summary>カーソルの所の書体、文字の大きさ、列の間隔（14ptのときの値）。訓点の文章でなければ偽。</summary>
        public bool Look(out string font, out double size, out double pitch)
        {
            dynamic sel = App.Selection;
            font = (string)sel.Font.NameFarEast ?? ""; size = (double)sel.Font.Size; pitch = 0;
            if (font == "") font = (string)sel.Characters[1].Font.NameFarEast;           // 2書体が混ざっているとき
            if (!IsKunten(font)) return false;
            if (size >= Undefined) size = (double)sel.Characters[1].Font.Size;
            if ((int)sel.ParagraphFormat.LineSpacingRule == 4) pitch = (double)sel.ParagraphFormat.LineSpacing * 14 / size;
            return true;
        }

        /// <summary>改行・空白・大きさなどを使ってよい所か。</summary>
        void NeedKunten()
        {
            string font; double size, pitch;
            if ((int)App.Documents.Count == 0 || !Look(out font, out size, out pitch)) throw new KuntenException("訓点の文章の中にカーソルを置いてから使ってください。");
        }

        /// <summary>
        /// 明朝とゴシックの切り替え。選んだ文字があればそこだけ、なければ枠の全体（枠の外なら段落）。
        /// まだ訓点の書式でない文章なら、左揃えと行の間隔も一緒に設定する。
        /// </summary>
        public string Face(string font)
        {
            string now; double size, pitch;
            NeedFont(font);
            if ((int)App.Documents.Count == 0 || !Look(out now, out size, out pitch) || pitch == 0) return FormatSelection(font);
            return Undoable("書体", () =>
            {
                var p = Current();
                var h = Here();
                dynamic r = h != null ? h.Range : p.Range;
                if (p.SelEnd > p.SelStart)
                {
                    // 漢字と仮名が別の書体に分かれると、仮名の置き場所が決まらない。まとまりごとに広げる
                    int s = Rules.Cut(p.Text, p.SelStart, true), e = Rules.Cut(p.Text, p.SelEnd);
                    r = p.Part(s, Math.Max(e, p.SelEnd));
                }
                r.Font.Name = font; r.Font.NameAscii = font; r.Font.NameOther = font; r.Font.NameFarEast = font;
                return "";
            });
        }

        /// <summary>文字の大きさか列の間隔を変える（0なら変えない）。選んだ文章があればその段落、なければ枠の全体（枠の外なら段落）。</summary>
        public string Look(double size, double pitch)
        {
            NeedKunten();
            if (size != 0 && (size < 5 || size > 72)) throw new KuntenException("文字の大きさは5〜72ptにしてください。");
            if (pitch != 0 && pitch < Geometry.Tight) throw new KuntenException("行の間隔が狭すぎます。送り仮名が隣の列の字に重なります。");
            return Undoable(size > 0 ? "文字の大きさ" : "行の間隔", () =>
            {
                dynamic sel = App.Selection;
                var h = Here();
                bool part = (int)sel.End > (int)sel.Start;
                dynamic r = part || h == null ? sel.Range : h.Range;
                bool room = h != null && (double)h.Range.Paragraphs[1].LeftIndent > 0;
                for (int i = 1; i <= (int)r.Paragraphs.Count; i++)
                {
                    dynamic p = r.Paragraphs[i];
                    if (!IsKunten((string)p.Range.Characters[1].Font.NameFarEast)) continue;
                    double old = SizeOf(p.Range), s = size > 0 ? size : old;
                    double gap = pitch > 0 ? pitch : (int)p.LineSpacingRule == 4 ? (double)p.LineSpacing * 14 / old : 40;
                    int level = Level((double)p.LeftIndent, old);
                    if (size > 0) p.Range.Font.Size = (float)s;
                    p.LineSpacingRule = 4; p.LineSpacing = (float)Geometry.Column(s, gap);
                    double left = (room ? Geometry.TopRoom(s) : 0) + level * Geometry.Step(s);
                    if (Math.Abs((double)p.LeftIndent - left) > .1) p.LeftIndent = (float)left;
                    if (room && ((double)p.SpaceBefore > 0 || (int)p.Range.Start == (int)h.Range.Start)) p.SpaceBefore = (float)Geometry.SideRoom(s, gap);
                }
                if (h == null) return "";
                int moved = JoinColumns(Here().Range, null);
                return (pitch > 0 && pitch < 34 ? "行の間隔が狭いので、2列に折った仮名や注番号の所では、隣の列と重なることがあります。" : "")
                    + (moved > 0 ? "列末で仮名が分かれる所を " + moved + " か所、改行で直しました。" : "");
            });
        }

        /// <summary>カーソルのある枠から文章があふれているか。</summary>
        public bool Overflows()
        {
            var h = Here();
            return h != null && IsKunten((string)h.Range.Characters[1].Font.NameFarEast) && !Fits(h);
        }

        /// <summary>文章が全部入るまで、枠を1列ずつ横へ広げる。</summary>
        public string Widen()
        {
            return Undoable("枠を広げる", () =>
            {
                var h = Here();
                if (h == null) throw new KuntenException("テキストボックスか表のマスの中にカーソルを置いてから使ってください。");
                if (Fits(h)) return "文章は全部入っています。";
                dynamic page = App.Selection.Sections[1].PageSetup;
                double size = SizeOf(h.Range.Paragraphs[1].Range), pitch = (double)h.Range.Paragraphs[1].LineSpacing * 14 / size, limit = Math.Max(h.W, (double)page.PageWidth - 20);
                for (int cols = Geometry.Columns(h.W, size, pitch) + 1; Geometry.Width(size, cols, pitch) <= limit; cols++)
                {
                    Width(h, Geometry.Width(size, cols, pitch));
                    if (Fits(h)) return "枠を広げて、" + cols + " 列入るようにしました。";
                }
                return "用紙の幅まで広げても入りきりません。文字を小さくするか、枠をたてに伸ばすか、文章を2つの枠に分けてください。";
            });
        }
        static void Width(Holder h, double w)
        {
            if (h.Shape != null) h.Shape.Width = (float)w; else h.Cell.Width = (float)w;
            h.W = w;
        }

        // ---- 改行と空白 ----

        /// <summary>s をカーソルの所へ入れる。漢字と仮名の間なら、まとまりの後ろへずらす。</summary>
        void Put(string s)
        {
            var p = Current();
            int at = Math.Min(Rules.Cut(p.Text, p.SelEnd > p.SelStart ? p.SelStart : p.SelEnd), p.Text.TrimEnd('\r', '\a').Length);
            Apply(p, new List<Edit> { new Edit(at, 0, s) });
            App.Selection.SetRange(p.Start + at + s.Length, p.Start + at + s.Length);
        }

        /// <summary>列をここで切る（段落の中の改行）。</summary>
        public string BreakColumn()
        {
            NeedKunten();
            return Undoable("列を切る", () => { Put("\v"); return ""; });
        }

        public string Space(int n)
        {
            NeedKunten();
            return Undoable("空白", () => { Put(new string(Rules.Blank, n)); return ""; });
        }

        /// <summary>
        /// カーソルのある列の頭に、空白を1字分入れる。自動で折り返した列なら、先に改行で列を固定する。
        /// 範囲を選んでいれば、範囲の中の、改行で始まるすべての列に入れる。
        /// </summary>
        public string HeadSpace()
        {
            NeedKunten();
            return Undoable("列の頭を空ける", () =>
            {
                var p = Current();
                if (p.SelEnd > p.SelStart)
                {
                    var edits = new List<Edit>();
                    foreach (int i in Rules.Heads(p.Text, p.SelStart, p.SelEnd)) edits.Add(new Edit(i, 0, Rules.Blank.ToString()));
                    int n = edits.Count;
                    Apply(p, edits);
                    App.Selection.SetRange(p.Start + p.SelStart, p.Start + p.SelEnd + n);
                    return "改行で始まる " + n + " 列の頭を空けました。";
                }
                App.ActiveDocument.Repaginate();
                App.Selection.HomeKey(5);                     // 見えている列の頭へ
                int head = Math.Max(0, (int)App.Selection.Start - p.Start), caret = p.SelEnd;
                bool cut = head == 0 || p.Text[head - 1] == '\v' || p.Text[head - 1] == '\r';
                if (!cut) head = Rules.Cut(p.Text, head, true);
                string s = (cut ? "" : "\v") + Rules.Blank;
                Apply(p, new List<Edit> { new Edit(head, 0, s) });
                caret = p.Start + (caret >= head ? caret + s.Length : caret);
                App.Selection.SetRange(caret, caret);
                return "";
            });
        }

        /// <summary>段落の全部の列を、頭から n 字分下げる（負なら戻す）。</summary>
        public string Shift(int n)
        {
            NeedKunten();
            return Undoable(n > 0 ? "段落を下げる" : "段落の下げを戻す", () =>
            {
                dynamic r = App.Selection.Range;
                int changed = 0;
                for (int i = 1; i <= (int)r.Paragraphs.Count; i++)
                {
                    dynamic p = r.Paragraphs[i];
                    double size = SizeOf(p.Range), left = (double)p.LeftIndent;
                    int level = Level(left, size), to = Math.Max(0, level + n);
                    if (to == level) continue;
                    p.CharacterUnitLeftIndent = 0f;
                    p.LeftIndent = (float)(left + (to - level) * Geometry.Step(size));
                    changed++;
                }
                var h = Here();
                if (h != null && changed > 0) JoinColumns(h.Range, null);
                return changed == 0 ? "この段落は下がっていません。" : "";
            });
        }

        /// <summary>改行と空白を取る。選んでいればその中、いなければカーソルのある段落。</summary>
        public string Clear()
        {
            NeedKunten();
            return Undoable("改行と空白を消す", () =>
            {
                var p = Current();
                bool range = p.SelEnd > p.SelStart;
                var edits = Rules.RemoveBlanks(p.Text, range ? p.SelStart : 0, range ? p.SelEnd : p.Text.Length);
                int before = 0;
                foreach (var e in edits) if (e.Start < p.SelEnd) before++;
                int breaks = 0;
                foreach (var e in edits) if (p.Text[e.Start] == '\v') breaks++;
                if (edits.Count == 0) return "消す改行と空白がありません。";
                Apply(p, edits);
                if (range) App.Selection.SetRange(p.Start + p.SelStart, p.Start + p.SelEnd - before);
                else App.Selection.SetRange(p.Start + p.SelEnd - before, p.Start + p.SelEnd - before);
                return "改行 " + breaks + " 個と空白 " + (edits.Count - breaks) + " 個を消しました。";
            });
        }

        // ---- 取り込み ----

        /// <summary>できあがった訓点の文字列を入れる。f.Place が「今」ならカーソルの所（選んでいればその文章と置き換え）、ほかは新しい枠。</summary>
        public string Paste(string text, FrameSpec f)
        {
            text = text.Replace("\r\n", "\r").Replace('\n', '\r').TrimEnd('\r');
            if (text == "") throw new KuntenException("入れる文章がありません。");
            NeedFont(f.Font);
            if (f.Place != "今")
            {
                f.Text = text; f.Cols = 1; f.BySize = false; f.Resolve();
                return Undoable("取り込み", () => Insert(f));
            }
            return Undoable("取り込み", () =>
            {
                dynamic sel = App.Selection;
                if (!Vertical(sel.Range)) throw new KuntenException("ここは横書きです。新しい枠に入れるほうを選んでください。");
                string font; double size, pitch;
                bool ready = Look(out font, out size, out pitch) && pitch > 0;
                var p = Current();
                int from = p.SelStart, to = p.SelEnd;
                string content = p.Text.TrimEnd('\r', '\a');
                if (to > from) { from = Math.Min(from, content.Length); to = Math.Min(to, content.Length); }
                else from = to = Math.Min(ready ? Rules.Cut(p.Text, to) : to, content.Length);
                p.Part(from, to).Text = text;
                dynamic r = p.Range.Document.Range(0, 0);
                r = App.Selection.Range; r.SetRange(p.Start + from, p.Start + from + text.Length);
                var h = Here();
                if (!ready)
                {
                    bool only = h != null && content.Length == to - from;
                    Format(r, f.Font, f.Size, f.Pitch);
                    if (only) Room(h.Range, f.Size, f.Pitch);
                }
                int end = p.Start + from + text.Length;
                int moved = JoinColumns(h != null ? Here().Range : r, null);
                App.Selection.SetRange(end + moved, end + moved);
                return moved > 0 ? "列末で仮名が分かれる所を " + moved + " か所、改行で直しました。" : "";
            });
        }

        /// <summary>枠の幅を、使っている列の数に合わせる。用紙の本文の幅で足りなければ、その幅のままにする。</summary>
        string Hug(FrameSpec f, double area)
        {
            var h = Here();
            double column = Geometry.Column(f.Size, f.Pitch);
            int cols;
            JoinColumns(h.Range, null);
            // テキストボックスは1列分の幅のまま（あふれた列の位置が正しく返る）、表のマスは広げて数える
            if (h.Shape == null) Width(h, Math.Max(f.W, area));
            h.Range.Document.Repaginate();
            cols = 1 + (int)Math.Round(Span(h) / column);
            if (Geometry.Width(f.Size, cols, f.Pitch) > area + column)
            {
                Width(h, area);
                return "文章が枠に入りきっていません（全部入れるには " + cols + " 列要ります）。文字を小さくするか、1列の字数を増やすか、文章を分けて2つの枠に入れてください。";
            }
            Width(h, Geometry.Width(f.Size, cols, f.Pitch));
            return Fits(h) ? "" : Widen();
        }

        static void NeedFont(string font)
        {
            if (!FontInstalled(font))
                throw new KuntenException("「" + font + "」がこのPCに入っていません。\n取説の「フォントを入れる」のとおりにインストールし、Wordを開き直してください。");
        }

        static bool Vertical(dynamic r) { return (int)r.Orientation == 1; }

        // ---- 枠 ----

        static dynamic ShapeOf(dynamic r)
        {
            dynamic doc = r.Document;
            foreach (dynamic s in Shapes(doc)) if ((bool)r.InRange(s.TextFrame.TextRange)) return s;
            return null;
        }

        /// <summary>文章の入る図形をすべて返す（グループの中も）。</summary>
        static IEnumerable<object> Shapes(dynamic doc)
        {
            foreach (dynamic s in doc.Shapes)
            {
                if ((int)s.Type == 6) { foreach (dynamic g in s.GroupItems) if (HasFrame(g)) yield return g; }
                else if (HasFrame(s)) yield return s;
            }
        }
        static bool HasFrame(dynamic s) { try { return (int)s.TextFrame.HasText != 0 || (int)s.Type == 17; } catch { return false; } }

        /// <summary>カーソルのある枠。なければ null。</summary>
        public Holder Here()
        {
            if ((int)App.Documents.Count == 0) return null;
            dynamic sel = App.Selection;
            if ((bool)sel.Information[12])
            {
                dynamic c = sel.Cells[1];
                var h = new Holder { Cell = c, Range = c.Range, W = (double)c.Width, H = (double)c.Height };
                if (h.H >= Undefined) h.H = 0;
                return h;
            }
            if ((int)sel.StoryType != 5) return null;
            dynamic s = ShapeOf(sel.Range);
            return s == null ? null : new Holder { Shape = s, Range = s.TextFrame.TextRange, W = (double)s.Width, H = (double)s.Height };
        }

        public string Frame(FrameSpec f)
        {
            f.Resolve();
            NeedFont(f.Font);
            return Undoable("訓点の枠", () => f.Place == "今" ? Refit(f) : Insert(f));
        }

        string Insert(FrameSpec f)
        {
            dynamic sel = App.Selection, doc = App.ActiveDocument;
            string text = "";
            if ((int)sel.StoryType == 5) throw new KuntenException("テキストボックスの中に、別の枠は入れられません。本文の側にカーソルを置いてください。");
            dynamic at = sel.Range;
            if (f.TakeSelection && (int)sel.End > (int)sel.Start)
            {
                if ((bool)sel.Information[12]) throw new KuntenException("表の中の文章は枠へ移せません。文章だけをコピーして使ってください。");
                // 枠は段落に結び付くので、最後の段落の記号は残して、先に文章だけを抜いておく
                text = ((string)at.Text).TrimEnd('\r', '\n');
                if (((string)at.Text).EndsWith("\r")) at.MoveEnd(1, -1);
                if ((int)at.End > (int)at.Start) at.Delete();
                at.Collapse(1);
            }
            else at.Collapse(0);
            dynamic r;
            if (f.Place == "箱")
            {
                dynamic para = at.Paragraphs[1].Range;
                dynamic s = doc.Shapes.AddTextbox(TateBox, 0f, 0f, (float)f.W, (float)f.H, para);
                s.TextFrame.AutoSize = 0;
                foreach (string side in new[] { "MarginLeft", "MarginRight", "MarginTop", "MarginBottom" })
                    ((object)s.TextFrame).GetType().InvokeMember(side, System.Reflection.BindingFlags.SetProperty, null, (object)s.TextFrame, new object[] { (float)Geometry.Pad });
                s.WrapFormat.Type = f.Wrap;
                s.RelativeHorizontalPosition = 2; s.RelativeVerticalPosition = 2;     // 段組みの左端・段落の上端から
                s.Left = 0f; s.Top = 0f; s.Width = (float)f.W; s.Height = (float)f.H;
                s.Line.Visible = f.Border ? -1 : 0;
                if (f.Border) { s.Line.Weight = 0.5f; s.Line.ForeColor.RGB = 0; }
                r = s.TextFrame.TextRange;
            }
            else
            {
                dynamic para = at.Paragraphs[1].Range;
                if (((string)para.Text).TrimEnd('\r', '\a').Length > 0)
                {
                    para.InsertParagraphAfter();
                    para = para.Paragraphs[para.Paragraphs.Count].Range;
                }
                para.Collapse(1);
                bool vertical = (int)para.Orientation == 1;
                dynamic t = doc.Tables.Add(para, 1, 1);
                dynamic cell = t.Cell(1, 1);
                t.AllowAutoFit = false;
                cell.Range.Orientation = 1;
                t.TopPadding = (float)Geometry.Pad; t.BottomPadding = (float)Geometry.Pad; t.LeftPadding = (float)Geometry.Pad; t.RightPadding = (float)Geometry.Pad;
                t.Rows[1].HeightRule = 2; t.Rows[1].Height = (float)f.H; cell.Width = (float)f.W;
                t.Rows.AllowBreakAcrossPages = 0;
                t.Borders.Enable = f.Border ? 1 : 0;
                r = cell.Range;
            }
            SetFrameStyle(r);
            if (f.Text != null) text = f.Text;
            if (text != "") r.InsertBefore(text);
            Format(r, f.Font, f.Size, f.Pitch);
            Room(r, f.Size, f.Pitch);
            string more = "";
            if (f.Text != null)
            {
                dynamic page = sel.Sections[1].PageSetup;
                r.Select();
                more = Hug(f, (double)page.PageWidth - (double)page.LeftMargin - (double)page.RightMargin);
                r = Here().Range;
            }
            else if (text != "") more = Arrange(r, f, null);
            r.Collapse(1); r.Select();
            return more;
        }

        /// <summary>今ある枠の大きさは変えずに、文字サイズ・列の間隔・改行を合わせる。</summary>
        string Refit(FrameSpec f)
        {
            var h = Here();
            if (h == null) throw new KuntenException("テキストボックスか表のマスの中にカーソルを置いてから使ってください。");
            if (h.Shape != null)
            {
                if ((int)h.Shape.TextFrame.Orientation != TateBox) h.Shape.TextFrame.Orientation = TateBox;
                h.Shape.TextFrame.AutoSize = 0;
                if (!f.BySize) { h.Shape.Height = (float)f.H; h.Shape.Width = (float)f.W; }
                foreach (string side in new[] { "MarginLeft", "MarginRight", "MarginTop", "MarginBottom" })
                    ((object)h.Shape.TextFrame).GetType().InvokeMember(side, System.Reflection.BindingFlags.SetProperty, null, (object)h.Shape.TextFrame, new object[] { (float)Geometry.Pad });
            }
            else
            {
                h.Range.Orientation = 1;
                h.Cell.TopPadding = (float)Geometry.Pad; h.Cell.BottomPadding = (float)Geometry.Pad; h.Cell.LeftPadding = (float)Geometry.Pad; h.Cell.RightPadding = (float)Geometry.Pad;
                h.Cell.HeightRule = 2; h.Cell.Height = (float)f.H;
                if (!f.BySize) h.Cell.Width = (float)f.W;
            }
            dynamic r = h.Range;
            // 文章があるときは、スタイルを当てると下線などが消えることがあるので当てない
            if (((string)r.Text).Trim('\r', '\a').Length == 0) SetFrameStyle(r);
            int[] levels = Levels(r);
            Format(r, f.Font, f.Size, f.Pitch);
            Room(r, f.Size, f.Pitch, levels);
            var now = Here();
            return Arrange(now.Range, f, now);
        }

        /// <summary>改行を入れ、文章が全部入る文字サイズを探し、割れた列を直す。</summary>
        string Arrange(dynamic r, FrameSpec f, Holder h)
        {
            if (h == null) { r.Select(); h = Here(); }
            if (f.Break) { Each((object)h.Range, Rules.RemoveBreaks); Each((object)h.Range, t => Rules.BreakEvery(t, f.Chars)); }
            double size = f.Size;
            if (f.FitText)
            {
                int[] levels = Levels(h.Range);
                // 二分探索。小さいほど入りやすいので、入る最大の大きさが見つかる
                int lo = 10, hi = 144;     // 0.5pt単位（5〜72pt）
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    Resize(h, mid / 2.0, f.Pitch, levels);
                    if (Fits(h)) lo = mid; else hi = mid - 1;
                }
                size = lo / 2.0;
                Resize(h, size, f.Pitch, levels);
            }
            int moved = JoinColumns(h.Range, null);
            string note = moved > 0 ? "列末で仮名が分かれる所を " + moved + " か所、改行で直しました。" : "";
            if (!Fits(h)) note += "文章が枠に入りきっていません。枠を広げるか、文字サイズを下げてください。";
            return note;
        }

        static void Resize(Holder h, double size, double pitch, int[] levels)
        {
            h.Range.Font.Size = (float)size;
            h.Range.ParagraphFormat.LineSpacing = (float)Geometry.Column(size, pitch);
            Room(h.Range, size, pitch, levels);
        }

        /// <summary>最後の字が枠の中に入っているか。</summary>
        bool Fits(Holder h)
        {
            h.Range.Document.Repaginate();
            if (((string)h.Range.Text).TrimEnd('\r', '\a').Length == 0) return true;
            // テキストボックスはWordが教えてくれる。ただし、列がちょうど収まるときも、画素への丸めで「あふれている」になることがある
            if (h.Shape != null && !(bool)h.Shape.TextFrame.Overflowing) return true;
            dynamic a = h.Range.Duplicate, b = h.Range.Duplicate;
            a.SetRange((int)h.Range.Start, (int)h.Range.Start); b.SetRange((int)h.Range.End - 1, (int)h.Range.End - 1);
            if (h.Shape == null && (int)a.Information[3] != (int)b.Information[3]) return false;
            return Span(h) + (double)h.Range.Paragraphs[1].LineSpacing + (double)h.Range.Paragraphs[1].SpaceBefore <= h.W - 2 * Geometry.Pad + (h.Shape == null ? .8 : 2);
        }

        /// <summary>
        /// 先頭の列から最後の列までの距離。あふれて見えない列も数えられる。
        /// 余りのある枠では、最後の列の位置は枠の左端として返る（最後の列の升が、残りの空き全体になるため）。
        /// </summary>
        static double Span(Holder h)
        {
            dynamic a = h.Range.Duplicate, b = h.Range.Duplicate;
            int start = (int)h.Range.Start, last = start + Math.Max(1, ((string)h.Range.Text).TrimEnd('\r', '\a').Length) - 1;
            a.SetRange(start, start); b.SetRange(last, last);
            return Math.Abs(Cross(a) - Cross(b));
        }

        /// <summary>段落ごとに規則を適用する。</summary>
        void Each(dynamic range, Func<string, List<Edit>> f)
        {
            for (int i = 1; i <= (int)range.Paragraphs.Count; i++)
            {
                dynamic pr = range.Paragraphs[i].Range;
                var p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start };
                var edits = f(p.Text);
                if (edits.Count > 0) Apply(p, edits);
            }
        }

        // ---- 列の割れ ----

        /// <summary>用紙の上での横の位置。縦書きなので、これが列を表す。</summary>
        static double Cross(dynamic r)
        {
            // 初めて聞いた所では、割り付けが済んでいても −1（不明）が返ることがある。すぐ聞き直すと正しい値になる
            for (int i = 0; i < 8; i++) { double x = Convert.ToDouble(r.Information[5]); if (x != -1) return x; }
            Unknown++;
            return double.NaN;
        }
        public static int Unknown;           // 何度聞いても位置がわからなかった回数（確認用）
        /// <summary>2つの字が別の列にあるか。位置がわからなければ、割れているとはみなさない（要らない改行を入れないため）。</summary>
        static bool Apart(dynamic a, dynamic b) { return Math.Abs(Cross(a) - Cross(b)) >= 2; }

        /// <summary>
        /// 親字と、それに付く最後の字が別の列に分かれている所を探し、親字の前で改行する。
        /// report があれば、直さずに場所を書き込む。戻り値は見つけた数。
        /// </summary>
        int JoinColumns(dynamic range, List<string> report)
        {
            int found = 0;
            range.Document.Repaginate();      // 書式を変えた直後は、古い割り付けの位置が返ることがある
            for (int i = 1; i <= (int)range.Paragraphs.Count; i++)
            {
                dynamic pr = range.Paragraphs[i].Range;
                var p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start };
                for (int k = 0; k < p.Text.Length; k++)
                {
                    if (Rules.ParentLength(p.Text, k) == 0) continue;
                    var c = Rules.Scan(p.Text, k);
                    k = c.End - 1;
                    if (!Rules.CanSplit(p.Text, c)) continue;      // 位置の問い合わせは1回10ミリ秒ほどかかるので、割れうる所だけ調べる
                    dynamic a = p.Part(c.Start, c.Start), b = p.Part(c.End - 1, c.End - 1);
                    if (!Apart(a, b)) continue;
                    found++;
                    if (report != null) { report.Add(p.Text.Substring(c.Start, c.End - c.Start)); continue; }
                    int at = Rules.BreakPosition(p.Text, c.Start);
                    if (at == 0 || p.Text[at - 1] == '\v') { found--; continue; }       // もう列の頭にある字は、改行では直らない
                    Apply(p, new List<Edit> { new Edit(at, 0, "\v") });
                    p.Text = p.Text.Insert(at, "\v");
                    p.Range = range.Paragraphs[i].Range;
                    range.Document.Repaginate();
                    k++;
                }
            }
            return found;
        }

        // ---- 点検 ----

        /// <summary>文書の中の訓点の段落を調べる。fix なら直す。戻り値は見つけたことの一覧。</summary>
        public List<string> Inspect(bool fix)
        {
            var found = new List<string>();
            foreach (dynamic r in KuntenRanges())
            {
                string head = Head((string)r.Text);
                if (!Vertical(r)) { found.Add("横書きになっています（自動では直しません）： " + head); continue; }
                for (int i = 1; i <= (int)r.Paragraphs.Count; i++)
                {
                    dynamic pr = r.Paragraphs[i].Range, pf = pr.ParagraphFormat;
                    string h = Head((string)pr.Text);
                    if ((int)pf.Alignment != 0) { found.Add("左揃えではありません： " + h); if (fix) pf.Alignment = 0; }
                    if ((int)pf.LineSpacingRule != 4)
                    {
                        found.Add("行間が固定ではありません： " + h);
                        double size = (double)pr.Characters[1].Font.Size;
                        if (fix) { pf.LineSpacingRule = 4; pf.LineSpacing = (float)Geometry.Column(size, 40); }
                    }
                    var p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start };
                    var mixed = Rules.FixMixed(p.Text);
                    foreach (var e in mixed) found.Add("ひらがなの後にカタカナが続き、重なって出ます： " + p.Text.Substring(e.Start, e.Length) + " → " + e.Text);
                    if (fix && mixed.Count > 0) { Apply(p, mixed); pr = r.Paragraphs[i].Range; p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start }; }
                    var blanks = Rules.FixBlanks(p.Text);
                    int moved = 0, wide = 0;
                    foreach (var e in blanks) if (e.Length == 0) moved += e.Text.Length; else if (e.Text != "") wide++;
                    if (moved > 0) found.Add("漢字と、それに付く字の間に空白があります（後ろへ移します）： " + h);
                    if (wide > 0) found.Add("半角などの空白があり、升目がずれます（全角にします）： " + h);
                    if (fix && blanks.Count > 0) { Apply(p, blanks); pr = r.Paragraphs[i].Range; p = new Para { Range = pr, Text = (string)pr.Text ?? "", Start = (int)pr.Start }; }
                    foreach (var span in OtherFonts(pr, p.Text))
                    {
                        string s = p.Text.Substring(span[0], span[1] - span[0]);
                        found.Add("訓点フォントでないので、並びが崩れます： " + (s.Trim('　', ' ') == "" ? "空白 " + s.Length + " 字" : Head(s)) + "（" + h + "）");
                        if (fix) { dynamic f = p.Part(span[0], span[1]).Font; string to = FirstFont(pr); f.Name = to; f.NameAscii = to; f.NameOther = to; f.NameFarEast = to; }
                    }
                }
                var split = new List<string>();
                JoinColumns(r, split);
                foreach (var s in split) found.Add("仮名などが次の列に分かれています： " + s);
                if (fix && split.Count > 0) JoinColumns(r, null);
                if (TooTight(r)) found.Add("設問記号や注番号が枠の端で切れるおそれがあります（自動では直しません。「枠に合わせる」で場所が取れます）： " + head);
            }
            return found;
        }

        /// <summary>段落の中の、訓点フォントでないために並びが崩れる字の範囲。混ざっていなければ、1字ずつは調べない。</summary>
        static List<int[]> OtherFonts(dynamic pr, string text)
        {
            var list = new List<int[]>();
            if ((string)pr.Font.NameFarEast != "") return list;
            int n = text.TrimEnd('\r', '\a').Length, at = (int)pr.Start;
            dynamic q = pr.Duplicate;
            for (int i = 0; i < n; i++)
            {
                if (!Rules.NeedsFont(text, i)) continue;
                q.SetRange(at + i, at + i + 1);
                if (IsKunten((string)q.Font.NameFarEast)) continue;
                if (list.Count > 0 && list[list.Count - 1][1] == i) list[list.Count - 1][1]++; else list.Add(new[] { i, i + 1 });
            }
            return list;
        }
        static string FirstFont(dynamic pr)
        {
            for (int i = 1; i <= (int)pr.Characters.Count; i++) { string s = (string)pr.Characters[i].Font.NameFarEast; if (IsKunten(s)) return s; }
            return Mincho;
        }

        /// <summary>枠の中に設問記号や注番号があるのに、端で切れないだけの場所がないか。</summary>
        static bool TooTight(dynamic r)
        {
            string t = (string)r.Text ?? "";
            bool label = false, note = t.IndexOf('＊') >= 0;
            for (int i = 0; i < t.Length && !label; i++) if (Rules.ParentLength(t, i) > 0) { var c = Rules.Scan(t, i); for (int k = c.Start; k < c.End; k++) label |= Rules.IsLabel(t[k]); }
            if (!label && !note) return false;
            bool cell = (bool)r.Information[12];
            dynamic s = cell || (int)r.StoryType != 5 ? null : ShapeOf(r);
            dynamic p = r.Paragraphs[1].Format;
            if (!cell && s == null || (int)p.LineSpacingRule != 4) return false;
            double k14 = (double)r.Characters[1].Font.Size / 14;
            double top = (double)p.LeftIndent + (cell ? 0 : (double)s.TextFrame.MarginTop);
            double side = (double)p.SpaceBefore + (double)p.LineSpacing / 2 + (cell ? (double)r.Cells[1].RightPadding : 0);
            return top < (label ? Geometry.Above : 4) * k14 || side < Geometry.Beside * k14;
        }

        static string Head(string s) { s = (s ?? "").Trim('\r', '\a', '\v', ' ', '　'); return s.Length > 12 ? s.Substring(0, 12) + "…" : s; }

        /// <summary>訓点フォントの段落の範囲。本文（表を含む）は書体の検索で、図形は1つずつ調べる。</summary>
        List<object> KuntenRanges()
        {
            var list = new List<object>();
            dynamic doc = App.ActiveDocument;
            foreach (string font in new[] { Mincho, Gothic })
            {
                dynamic r = doc.Content;
                int end = (int)r.End;
                r.Find.ClearFormatting();
                r.Find.Font.NameFarEast = font;
                r.Find.Text = ""; r.Find.Format = true; r.Find.Forward = true; r.Find.Wrap = 0;
                int from = 0;
                while ((bool)r.Find.Execute())
                {
                    int s = (int)r.Start, e = (int)r.End;
                    if (e <= s || s < from) break;       // 表の終わりでは、検索が同じ所へ戻ることがある
                    dynamic whole = r.Duplicate;
                    whole.SetRange((int)r.Paragraphs[1].Range.Start, (int)r.Paragraphs[r.Paragraphs.Count].Range.End);
                    // 表のマスは1つずつ分ける（位置を比べるのは同じマスの中だけ）
                    if ((bool)whole.Information[12])
                    {
                        foreach (dynamic c in whole.Cells) list.Add(c.Range);
                        e = Math.Max(e, (int)whole.Cells[whole.Cells.Count].Range.End);
                    }
                    else if (((string)whole.Text).Trim('\r').Length > 0) list.Add(whole);
                    int next = Math.Max(e, (int)whole.End);
                    if (next >= end) break;
                    from = next;
                    r.SetRange(next, end);
                }
            }
            foreach (dynamic s in Shapes(doc))
                if ((int)s.TextFrame.HasText != 0 && IsKunten((string)s.TextFrame.TextRange.Characters[1].Font.NameFarEast)) list.Add(s.TextFrame.TextRange);
            return list;
        }

        // ---- 文字で打つ ----

        public string SelectedText()
        {
            dynamic sel = App.Selection;
            return (int)sel.End > (int)sel.Start ? ((string)sel.Text ?? "").TrimEnd('\r', '\a') : "";
        }

        /// <summary>選んだ文章を after に直す（違う所だけ）。選んでいなければカーソルの所へ入れる。</summary>
        public string Write(string before, string after)
        {
            return Undoable("訓点の文字", () =>
            {
                dynamic sel = App.Selection;
                int start = (int)sel.Start;
                dynamic r = sel.Range.Duplicate;
                if (before == "")
                {
                    r.InsertBefore(after);
                    int end = start + after.Length;
                    App.Selection.SetRange(end, end);
                }
                else
                {
                    var p = new Para { Range = r, Text = before, Start = start };
                    var e = Rules.Difference(before, after);
                    if (e.Length > 0 || e.Text != "") Apply(p, new List<Edit> { e });
                    App.Selection.SetRange(start, start + after.Length);
                }
                return IsKunten((string)App.Selection.Font.NameFarEast) ? "" : "この場所は訓点フォントではありません。タブの「明朝」か「ゴシック」を押すと正しい位置に並びます。";
            });
        }

        // ---- 候補ボックスのための情報 ----

        /// <summary>
        /// 画面の点 at が、親字か、それに付く小さい字の上にあるか。place は親字の正方形。
        /// 小さい字は右へ約1字分、設問記号は上へ、下は次の親字の前まで（字間を広げる長い仮名ならもう1字分）はみ出す。
        /// </summary>
        static bool OnLetter(Rectangle place, Point at, bool longKana)
        {
            double em = place.Width;
            return at.X >= place.Left - .5 * em && at.X <= place.Right + 1.25 * em
                && at.Y >= place.Top - .5 * em && at.Y <= place.Bottom + (longKana ? 1.9 : .75) * em;
        }

        /// <summary>Wordが返す、字の入る升（列の幅×送り）。最後の列では残りの空き全体、最初の列では前の間隔も含み、字はどれも右端の列にある。</summary>
        Rectangle Cell(dynamic r)
        {
            object[] a = { 0, 0, 0, 0, r };
            var m = new System.Reflection.ParameterModifier(5);
            m[0] = m[1] = m[2] = m[3] = true;
            object w = App.ActiveWindow;
            try { w.GetType().InvokeMember("GetPoint", System.Reflection.BindingFlags.InvokeMethod, null, w, a, new[] { m }, null, null); }
            catch (System.Reflection.TargetInvocationException) { return Rectangle.Empty; }        // 画面の外にあるときなど
            return new Rectangle((int)a[0], (int)a[1], (int)a[2], (int)a[3]);
        }

        /// <summary>親字の、画面での正方形。取れないときは Rectangle.Empty。</summary>
        Rectangle Letter(Para p, Cluster c)
        {
            dynamic r = p.Part(c.Start, c.BodyEnd), f = r.ParagraphFormat;
            Rectangle cell = Cell(r);
            double size = (double)r.Font.Size, em = cell.Height * 14.0 / 24, pitch = cell.Width, lead = 0;
            if (cell.Height <= 0 || size >= Undefined) return Rectangle.Empty;
            if ((int)f.LineSpacingRule == 4) pitch = Math.Min(pitch, (double)f.LineSpacing * em / size);
            if ((double)f.SpaceBefore > 0 && Cell(p.Part(0, 1)).Right == cell.Right) lead = (double)f.SpaceBefore * em / size;
            int side = (int)Math.Round(em);
            return new Rectangle((int)Math.Round(cell.Right - lead - pitch / 2 - em / 2), cell.Top, side, side);
        }

        /// <summary>段落の最後の列か。空いた所をクリックすると、カーソルはここへ来る。</summary>
        static bool LastColumn(Para p, Cluster c)
        {
            int end = p.Text.TrimEnd('\r', '\a').Length;
            return end <= c.End || !Apart(p.Part(c.End, c.End), p.Part(end, end));
        }

        /// <summary>
        /// カーソルの親字と、画面での位置（取れないときは Rectangle.Empty）。
        /// クリックした点 at を渡すと、その点の字を選ぶ。字の上半分を押すとカーソルは前の字の側に入るので、後ろの字も調べる。
        /// 点が字の上にない（余白や、文章の後の空き）なら偽。caret は、選んだ字に返り点を付けるためのカーソルの位置（今のままでよければ−1）。
        /// spot は、選んだ字の仮名を直すための控え。
        /// </summary>
        public bool CaretInfo(Point? at, out string expected, out Rectangle place, out int caret, out Spot spot)
        {
            expected = ""; place = Rectangle.Empty; caret = -1; spot = null;
            dynamic sel = App.Selection;
            if ((int)sel.Type != 1 || !IsKunten((string)sel.Font.NameFarEast)) return false;
            var p = Current();
            var c = Rules.Find(p.Text, p.SelEnd);
            if (c == null) return false;
            place = Letter(p, c);
            if (at != null)
            {
                int j = p.SelEnd;
                while (j < p.Text.Length && Rules.IsOpen(p.Text[j])) j++;
                var next = j > c.Start && Rules.ParentLength(p.Text, j) > 0 ? Rules.Scan(p.Text, j) : null;
                var there = next == null ? Rectangle.Empty : Letter(p, next);
                bool on = place.IsEmpty || OnLetter(place, at.Value, Rules.CanSplit(p.Text, c));
                if (!there.IsEmpty && OnLetter(there, at.Value, false) && (!on || at.Value.Y >= there.Top)) { c = next; place = there; caret = p.Start + c.BodyEnd; }
                else if (!on)
                {
                    if (LastColumn(p, c)) return false;
                    place = Rectangle.Empty;                  // 文章の途中なら字を押したはず。箱はマウスの横に出す
                }
            }
            expected = Rules.Expected(p.Text, c.Start);
            spot = new Spot { Range = p.Part(c.Start, c.End), Text = p.Text.Substring(c.Start, c.End - c.Start), Kana = ReadKana(p, c) };
            return true;
        }
    }
}
