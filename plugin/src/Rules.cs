// 訓点の文字列だけを扱う規則。Wordには触れない。
// 小文字や返り点の置き場所はフォントが決める。ここでは「どの文字をどの順に並べるか」だけを決める。
// 並びの順: 親字 → 設問記号 → 仮名（：／＼） → ＾ → 注番号 → 返り点 → 句読点・閉じ括弧 → 線
using System;
using System.Collections.Generic;
using System.Text;

namespace Kunten
{
    /// <summary>文字列の一部分の置き換え。</summary>
    public sealed class Edit
    {
        public int Start, Length;
        public string Text;
        public Edit(int start, int length, string text) { Start = start; Length = length; Text = text; }

        public static string Apply(string t, IList<Edit> edits)
        {
            var sorted = new List<Edit>(edits);
            sorted.Sort((a, b) => b.Start.CompareTo(a.Start));
            foreach (var e in sorted) t = t.Substring(0, e.Start) + e.Text + t.Substring(e.Start + e.Length);
            return t;
        }

        /// <summary>置き換えた後のカーソルの位置。置き換えた所より前にあれば、そのすぐ後へ進める。</summary>
        public int Caret(int caret)
        {
            return caret > Start + Length ? caret + Text.Length - Length : Start + Text.Length;
        }
    }

    /// <summary>親字1つと、それに付く文字のまとまり。</summary>
    public sealed class Cluster
    {
        public int Start;     // 親字の位置
        public int BodyEnd;   // 親字の終わり（異体字の指定を含む）
        public int End;       // 付く文字の終わり
    }

    /// <summary>親字1つに付いている仮名を、読みと送りに分けたもの。箱の欄に出し、欄で直した後に書き戻すために使う。</summary>
    public sealed class KanaPart
    {
        public string Yomi = "", Okuri = "";                    // 送りは紙面と同じカタカナ。2列に折る所には「／」が入る
        public string Problem = "";                             // 欄では直せない形のとき、その理由
        internal int Main, MainLength;                          // 読みと送りのある範囲（「＾」を含む）。仮名がなければ、入れる位置
        internal int Late = -1, LateLength;                     // 閉じ括弧の後ろに置いた送り仮名（事』ニ：）の範囲
        internal string Raise = "", LateRaise = "";             // 仮名の後ろの「＾」
        internal bool Low;                                      // 下げて置く形（ニ：）
    }

    public static class Rules
    {
        public const char Goufu = '㆐', Colon = '：', Raise = '＾';
        const string Opens = "「『（【〔〈《［｛", Closes = "」』）】〕〉》］｝", Kuto = "、。，．､｡", Lines = "｜‖～〜", Folds = "／＼￥";

        public static bool IsHira(char c) { return c >= 'ぁ' && c <= 'ゖ' || c == 'ゝ' || c == 'ゞ'; }
        public static bool IsKata(char c) { return c >= 'ァ' && c <= 'ヺ' || c == 'ヽ' || c == 'ヾ'; }
        public static bool IsKana(char c) { return IsHira(c) || IsKata(c) || c == 'ー'; }
        public static bool IsKaeri(char c) { return c >= '㆑' && c <= '㆟'; }
        public static bool IsOpen(char c) { return Opens.IndexOf(c) >= 0; }
        public static bool IsLabel(char c) { return c >= 'Ａ' && c <= 'Ｚ' || c >= 'ａ' && c <= 'ｚ' || c >= '㋐' && c <= '㋙' || c >= 'Ⅰ' && c <= 'Ⅹ'; }
        static bool IsDigit(char c) { return c >= '０' && c <= '９'; }

        /// <summary>親字の長さ（漢字でなければ0）。後ろに付く異体字の指定は含めない。</summary>
        public static int ParentLength(string t, int i)
        {
            if (i < 0 || i >= t.Length) return 0;
            char c = t[i];
            if (c >= '㐀' && c <= '鿿' || c >= '\uF900' && c <= '\uFAFF' || c == '々' || c == '〇' || c == '〻') return 1;
            if (c >= '\uD840' && c <= '\uD888' && i + 1 < t.Length && char.IsLowSurrogate(t[i + 1])) return 2;
            return 0;
        }

        public static Cluster Scan(string t, int parent)
        {
            var c = new Cluster { Start = parent };
            int i = parent + ParentLength(t, parent);
            while (i < t.Length && (t[i] >= '\uFE00' && t[i] <= '\uFE0F' || t[i] == '\uDB40' && i + 1 < t.Length))
                i += t[i] == '\uDB40' ? 2 : 1;
            c.BodyEnd = i;
            bool note = false;
            for (; i < t.Length; i++)
            {
                char x = t[i];
                bool digit = note && IsDigit(x);
                if (!(digit || IsKana(x) || x == Colon || x == Raise || Folds.IndexOf(x) >= 0 || x == '＊' || x == Goufu || IsKaeri(x)
                      || Kuto.IndexOf(x) >= 0 || Closes.IndexOf(x) >= 0 || Lines.IndexOf(x) >= 0 || IsLabel(x))) break;
                note = digit || x == '＊';
            }
            c.End = i;
            return c;
        }

        /// <summary>カーソルが属する親字。すぐ前に親字がなければ、すぐ後の親字。</summary>
        public static Cluster Find(string t, int caret)
        {
            for (int i = Math.Min(caret, t.Length) - 1; i >= 0; i--)
            {
                if (ParentLength(t, i) == 0) continue;
                var c = Scan(t, i);
                if (c.End >= caret) return c;
                break;
            }
            int j = Math.Min(caret, t.Length);
            while (j < t.Length && IsOpen(t[j])) j++;
            return ParentLength(t, j) > 0 ? Scan(t, j) : null;
        }

        // ---- 返り点 ----

        /// <summary>返り点を入れる位置。仮名と注番号の後、句読点の直前（「一。」は続いているときだけ、フォントが少し上げる）。</summary>
        static int KaeriSlot(string t, Cluster c)
        {
            int slot = c.BodyEnd;
            bool stop = false;
            for (int i = c.BodyEnd; i < c.End; i++)
            {
                stop |= Kuto.IndexOf(t[i]) >= 0 || Closes.IndexOf(t[i]) >= 0;
                if (IsKana(t[i]) || t[i] == Colon || t[i] == Raise || Folds.IndexOf(t[i]) >= 0 || t[i] == '＊' || IsDigit(t[i]) || IsLabel(t[i])
                    || !stop && Lines.IndexOf(t[i]) >= 0) slot = i + 1;
            }
            return slot;
        }

        /// <summary>親字の返り点を mark にする。すでにあれば置き換え、空文字なら消す。</summary>
        public static Edit SetKaeri(string t, Cluster c, string mark)
        {
            for (int i = c.BodyEnd; i < c.End; i++)
            {
                if (!IsKaeri(t[i])) continue;
                int e = i;
                while (e < c.End && IsKaeri(t[e])) e++;
                return new Edit(i, e - i, mark);
            }
            return new Edit(KaeriSlot(t, c), 0, mark);
        }

        /// <summary>熟語をつなぐ線（合符）を付ける。付いていれば外す。</summary>
        public static Edit ToggleGoufu(string t, Cluster c)
        {
            for (int i = c.BodyEnd; i < c.End; i++) if (t[i] == Goufu) return new Edit(i, 1, "");
            int slot = KaeriSlot(t, c);
            while (slot < c.End && IsKaeri(t[slot])) slot++;
            return new Edit(slot, 0, Goufu.ToString());
        }

        static readonly string[] Groups = { "㆒㆓㆔㆕", "㆖㆗㆘", "㆙㆚㆛㆜", "㆝㆞㆟" };

        /// <summary>同じ文の前のほうで開いたままの点から、次に来そうな返り点を返す（二の後なら一、下の後なら中と上）。</summary>
        public static string Expected(string t, int parent)
        {
            var open = new int[Groups.Length];
            for (int i = 0; i < parent; i++)
            {
                if (t[i] == '。' || t[i] == '\r') Array.Clear(open, 0, open.Length);
                for (int g = 0; g < Groups.Length; g++)
                {
                    int k = Groups[g].IndexOf(t[i]);
                    if (k >= 0) open[g] = k;
                }
            }
            var s = new StringBuilder();
            for (int g = 0; g < Groups.Length; g++)
            {
                if (open[g] == 0) continue;
                s.Append(Groups[g][open[g] - 1]);
                if (g == 1 && open[g] == 2) s.Append('㆖');   // 中を使わず下から上へ返る形
            }
            return s.ToString();
        }

        // ---- 仮名 ----

        static char Hira(char c) { return c >= 'ァ' && c <= 'ヶ' || c == 'ヽ' || c == 'ヾ' ? (char)(c - 0x60) : c; }
        static char Kata(char c) { return IsHira(c) ? (char)(c + 0x60) : c; }
        public static string ToHira(string s) { return Map(s, Hira); }
        public static string ToKata(string s) { return Map(s, Kata); }
        static string Map(string s, Func<char, char> f)
        {
            var a = s.ToCharArray();
            for (int i = 0; i < a.Length; i++) a[i] = f(a[i]);
            return new string(a);
        }

        /// <summary>読み y と送り o を、フォントが正しく並べる文字列にする。</summary>
        internal static string Compose(string y, string o)
        {
            if (o == "") return ToHira(y);
            return y == "" ? ToKata(o) : ToHira(y) + Colon + ToHira(o);
        }

        /// <summary>仮名と「：」だけの続きを、範囲 [from, to) の中から順に返す。</summary>
        static IEnumerable<int[]> Segments(string t, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (!IsKana(t[i])) continue;
                int e = i;
                while (e < to && (IsKana(t[e]) || t[e] == Colon)) e++;
                yield return new[] { i, e };
                i = e;
            }
        }

        /// <summary>折り返し（／）や左の読み（＼）の後は、フォントが必ずカタカナで出すので触らない。「ニ：」（下げて置く形）も同じ。</summary>
        static bool Fixed(string t, int s, int e)
        {
            return s > 0 && Folds.IndexOf(t[s - 1]) >= 0 || t[e - 1] == Colon;
        }

        /// <summary>仮名の続きを読みと送りに分ける。混ざっていて崩れる形（ひそカニ）も、カタカナから後を送りとみなす。</summary>
        static void Split(string s, out string y, out string o)
        {
            int k = s.IndexOf(Colon);
            if (k >= 0) { y = s.Substring(0, k); o = s.Substring(k + 1).Replace(Colon.ToString(), ""); return; }
            for (k = 0; k < s.Length && !IsKata(s[k]); k++) { }
            y = s.Substring(0, k); o = s.Substring(k);
        }

        /// <summary>
        /// 送り仮名にする。範囲を選んでいれば、選んだ所から後を送り仮名にする。
        /// 選んでいなければカーソルの親字の仮名を変え、押すたびに区切りを変える（全部送り → 最後の1字 → 2字 → … → 全部読み）。
        /// </summary>
        public static List<Edit> Okuri(string t, int selStart, int selEnd)
        {
            var edits = new List<Edit>();
            string y, o;
            if (selEnd > selStart)
            {
                foreach (var g in Segments(t, 0, t.Length))
                {
                    if (g[1] <= selStart || g[0] >= selEnd || Fixed(t, g[0], g[1])) continue;
                    string s = t.Substring(g[0], g[1] - g[0]);
                    int cut = Math.Max(0, selStart - g[0]);
                    y = s.Substring(0, cut).Replace(Colon.ToString(), ""); o = s.Substring(cut).Replace(Colon.ToString(), "");
                    Add(edits, g, s, Compose(y, o));
                }
                return edits;
            }
            var seg = SegmentAt(t, selEnd);
            if (seg == null) return edits;
            string now = t.Substring(seg[0], seg[1] - seg[0]);
            Split(now, out y, out o);
            string all = y + o;
            int inside = selEnd - seg[0], n = o.Length;
            if (Compose(y, o) != now) { }                                              // 崩れる形は、まず正しい形に直す
            else if (n == 0 && inside > 0 && inside < all.Length) n = all.Length - inside;   // カーソルの所で分ける
            else n = n == 0 ? all.Length : n == all.Length ? (n == 1 ? 0 : 1) : (n + 1) % all.Length;
            Add(edits, seg, now, Compose(all.Substring(0, all.Length - n), all.Substring(all.Length - n)));
            return edits;
        }

        /// <summary>読み仮名にする（ひらがなにして「：」を取る）。</summary>
        public static List<Edit> Yomi(string t, int selStart, int selEnd)
        {
            var edits = new List<Edit>();
            var list = new List<int[]>();
            if (selEnd > selStart) { foreach (var g in Segments(t, 0, t.Length)) if (g[1] > selStart && g[0] < selEnd) list.Add(g); }
            else { var g = SegmentAt(t, selEnd); if (g != null) list.Add(g); }
            foreach (var g in list)
            {
                if (Fixed(t, g[0], g[1])) continue;
                string s = t.Substring(g[0], g[1] - g[0]);
                Add(edits, g, s, ToHira(s.Replace(Colon.ToString(), "")));
            }
            return edits;
        }

        static void Add(List<Edit> edits, int[] g, string before, string after)
        {
            if (after != before) edits.Add(new Edit(g[0], g[1] - g[0], after));
        }

        static int[] SegmentAt(string t, int caret)
        {
            var c = Find(t, caret);
            if (c == null) return null;
            int[] last = null;
            foreach (var g in Segments(t, c.BodyEnd, c.End))
            {
                if (Fixed(t, g[0], g[1])) continue;
                if (g[0] <= caret && caret <= g[1]) return g;
                last = g;
            }
            return last;
        }

        /// <summary>ひらがなの直後にカタカナが続く形（ひそカニ）は重なって出るので、「：」の形に直す。</summary>
        public static List<Edit> FixMixed(string t)
        {
            var edits = new List<Edit>();
            foreach (var g in Segments(t, 0, t.Length))
            {
                if (Fixed(t, g[0], g[1])) continue;
                bool attached = false;
                for (int i = g[0] - 1; i >= 0 && !attached; i--)
                {
                    if (ParentLength(t, i) > 0) attached = Scan(t, i).End >= g[1];
                    if (ParentLength(t, i) > 0 || t[i] == '\r' || t[i] == '\v') break;
                }
                string s = t.Substring(g[0], g[1] - g[0]), y, o;
                Split(s, out y, out o);
                if (attached && y != "" && o != "" && s.IndexOf(Colon) < 0) Add(edits, g, s, Compose(y, o));
            }
            return edits;
        }

        // ---- 仮名を欄で直す ----

        const char Fold = '／';
        static bool IsLeft(char c) { return c == '＼' || c == '￥'; }
        static bool IsKanaPart(char c) { return IsKana(c) || c == Colon || c == Raise || c == Fold || IsLeft(c); }
        static int KanaCount(string s) { int n = 0; foreach (char c in s) if (IsKana(c)) n++; return n; }

        /// <summary>親字に付いた仮名を読み取る。欄で直せない形なら、Problem に理由を入れる（文字列は変えない）。</summary>
        public static KanaPart ReadKana(string t, Cluster c)
        {
            int slot = c.BodyEnd;
            while (slot < c.End && IsLabel(t[slot])) slot++;
            var k = new KanaPart { Main = slot };
            var main = new List<int[]>();
            for (int i = c.BodyEnd; i < c.End; i++)
            {
                if (!IsKanaPart(t[i])) continue;
                int s = i, cut = -1;
                for (; i < c.End && IsKanaPart(t[i]); i++) if (cut < 0 && IsLeft(t[i])) cut = i;
                // 「＼」から後は再読文字の左の読み。そのまま残すので、中を見るのは崩れた形かどうかだけ
                if (cut >= 0) for (int j = cut + 1; j < i; j++) if (IsLeft(t[j]) || t[j] == Colon || t[j] == Fold) return Cannot(k, "左の読み（＼）の後に「" + t[j] + "」があります");
                int e = cut < 0 ? i : cut;
                if (KanaCount(t.Substring(s, e - s)) > 0) main.Add(new[] { s, e });
                else if (s == slot) while (k.MainLength < e - s && (t[s + k.MainLength] == Colon || t[s + k.MainLength] == Fold)) k.MainLength++;   // 仮名を消した後に残った印
            }
            if (main.Count == 0) return k;
            if (main.Count > 2) return Cannot(k, "仮名が3か所以上に分かれています");
            var last = main[main.Count - 1];
            var a = ReadRun(k, t.Substring(last[0], last[1] - last[0]));
            if (k.Problem != "") return k;
            bool late = a.Yomi == "" && AfterClose(t, main.Count == 2 ? main[0][1] : c.BodyEnd, last[0]);
            if (main.Count == 2 && !late) return Cannot(k, "仮名が2か所に分かれています");
            k.Okuri = a.Okuri; k.Low = a.Low;
            if (!late) { k.Yomi = a.Yomi; k.Raise = a.Raise; k.Main = last[0]; k.MainLength = last[1] - last[0]; return k; }
            k.Late = last[0]; k.LateLength = last[1] - last[0]; k.LateRaise = a.Raise;
            if (main.Count == 1) return k;
            var b = ReadRun(k, t.Substring(main[0][0], main[0][1] - main[0][0]));
            if (k.Problem != "") return k;
            if (b.Okuri != "") return Cannot(k, "閉じ括弧の前と後ろの両方に、送り仮名があります");
            k.Yomi = b.Yomi; k.Raise = b.Raise; k.Main = main[0][0]; k.MainLength = main[0][1] - main[0][0];
            return k;
        }
        static KanaPart Cannot(KanaPart k, string why) { k.Problem = why; return k; }
        static bool AfterClose(string t, int from, int to)
        {
            for (int i = from; i < to; i++) if (Closes.IndexOf(t[i]) >= 0) return true;
            return false;
        }

        /// <summary>仮名の続き1つを、読み・送り・「＾」に分ける。崩れた形なら k に理由を入れる。</summary>
        static KanaPart ReadRun(KanaPart k, string s)
        {
            var a = new KanaPart();
            string body = s.TrimEnd(Raise);
            a.Raise = s.Substring(body.Length);
            if (body.IndexOf(Raise) >= 0) { Cannot(k, "「＾」が仮名の途中にあります"); return a; }
            body = body.Replace("：：", "／");                                        // フォントは「：：」も「／」とみなす
            int fold = body.IndexOf(Fold);
            string first = fold < 0 ? body : body.Substring(0, fold), inner = fold < 0 ? "" : body.Substring(fold + 1), y, o;
            if (inner.IndexOf(Fold) >= 0) { Cannot(k, "2列に折る「／」が2つ以上あります"); return a; }
            if (inner.IndexOf(Colon) >= 0) { Cannot(k, "2列に折る「／」の後に「：」があります"); return a; }
            if (fold < 0 && first.Length > 1 && first.IndexOf(Colon) == first.Length - 1)   // 「ニ：」は下げて置く送り仮名。「ひそ：」は送りをまだ打っていない形
            {
                first = first.Substring(0, first.Length - 1);
                Split(first, out y, out o);
                a.Low = y == "" && o != "";
            }
            else Split(first, out y, out o);
            foreach (char c in y) if (IsKata(c)) { Cannot(k, "「：」の前にカタカナがあります"); return a; }
            a.Yomi = y;
            a.Okuri = ToKata(o) + (inner == "" ? "" : Fold + ToKata(inner));
            return a;
        }

        /// <summary>
        /// 欄に打った字を整える（読みはひらがな、送りはカタカナ、半角は全角、空白は取る）。入れられないものがあれば、理由を返す。
        /// </summary>
        public static string CleanKana(ref string y, ref string o)
        {
            y = ToHira(Tidy(y)); o = ToKata(Tidy(o));
            for (int n = 0; n < 2; n++)
                for (int i = 0; i < (n == 0 ? y : o).Length; i++)
                {
                    string s = n == 0 ? y : o; char c = s[i];
                    if (c == Colon) return "「：」は自動で入ります。打たないでください。";
                    if (c == Fold && n == 1) continue;
                    if (c == Fold || IsLeft(c) || c == Raise) return "「" + c + "」は、この欄では使えません。";
                    if (!IsKana(c)) return "「" + (char.IsHighSurrogate(c) && i + 1 < s.Length ? s.Substring(i, 2) : c.ToString()) + "」は仮名ではありません。";
                }
            for (int i = 0; i < y.Length; i++)
            {
                if (IsKata(y[i])) return "「" + y[i] + "」は読み仮名に使えません。";
                if (y[i] == 'ー' && i + 1 < y.Length) return "読みの途中の「ー」は使えません（後の字がカタカナで出るため）。";
            }
            int f = o.IndexOf(Fold);
            if (f < 0) return "";
            if (o.IndexOf(Fold, f + 1) >= 0) return "2列に折る「／」は1つだけです。";
            if (f == o.Length - 1) { o = o.Substring(0, f); return ""; }                      // 折った後の字がない
            if (y == "" && f == 0) { o = o.Substring(1); return ""; }                         // 折る前の字がない
            return y.Length + f > 6 || o.Length - f - 1 > 6 ? "2列に折るときは、1列に6字までです。" : "";
        }
        static string Tidy(string s)
        {
            var b = new StringBuilder();
            foreach (char c in (s ?? "").Normalize(NormalizationForm.FormKC)) if (!char.IsWhiteSpace(c)) b.Append(c == '/' ? Fold : c == ':' ? Colon : c == '\\' ? '＼' : c == '^' ? Raise : c);
            return b.ToString();
        }

        static string Join(string y, string o)
        {
            int f = o.IndexOf(Fold);
            if (f < 0) return Compose(y, o);
            string inner = o.Substring(f + 1);
            return Compose(y, o.Substring(0, f)) + Fold + (y == "" ? ToKata(inner) : ToHira(inner));
        }

        /// <summary>
        /// 親字の仮名を、読み y・送り o にする（CleanKana を通したもの）。仮名のある所だけを変え、
        /// 設問記号・左の読み・注番号・返り点・句読点・括弧・線には触れない。「＾」は、仮名が残る間は残す。変える所がなければ空。
        /// </summary>
        public static List<Edit> WriteKana(string t, Cluster c, string y, string o)
        {
            var edits = new List<Edit>();
            var k = ReadKana(t, c);
            if (k.Problem != "" || y == k.Yomi && o == k.Okuri) return edits;
            string okuri = o != "" && k.Low && (y == "" || k.Late >= 0) && o.IndexOf(Fold) < 0 ? ToKata(o) + Colon : null;      // 下げて置く形のまま
            if (k.Late >= 0)
            {
                if (y != k.Yomi) Replace(edits, t, k.Main, k.MainLength, y == "" ? "" : y + k.Raise);
                if (o != k.Okuri) Replace(edits, t, k.Late, k.LateLength, o == "" ? "" : (okuri ?? Join("", o)) + k.LateRaise);
            }
            else Replace(edits, t, k.Main, k.MainLength, y + o == "" ? "" : (okuri ?? Join(y, o)) + k.Raise);
            return edits;
        }
        static void Replace(List<Edit> edits, string t, int start, int length, string after)
        {
            var e = Difference(t.Substring(start, length), after);
            if (e.Length > 0 || e.Text != "") edits.Add(new Edit(start + e.Start, e.Length, e.Text));
        }

        // ---- 改行 ----

        /// <summary>
        /// 列末で割れることがあるか。親字に付く字のうち自分の送りを持つのは、字間を広げる所
        /// （1列に4字以上の仮名、閉じ括弧の続き、閉じ括弧と開き括弧の続き）だけなので、調べるのはそこに限る。
        /// </summary>
        public static bool CanSplit(string t, Cluster c)
        {
            int closes = 0;
            for (int i = c.BodyEnd; i < c.End; i++) if (Closes.IndexOf(t[i]) >= 0) closes++;
            if (closes > 1 || closes == 1 && c.End < t.Length && IsOpen(t[c.End])) return true;
            foreach (var g in Segments(t, c.BodyEnd, c.End)) if (t.Substring(g[0], g[1] - g[0]).Replace(Colon.ToString(), "").Length >= 4) return true;
            return false;
        }


        /// <summary>親字の前で改行するときの位置。開き括弧は親字と一緒に次の列へ送る。</summary>
        public static int BreakPosition(string t, int parent)
        {
            while (parent > 0 && IsOpen(t[parent - 1])) parent--;
            return parent;
        }

        /// <summary>1列の親字が n 字になるように改行（段落内の改行）を入れる。</summary>
        public static List<Edit> BreakEvery(string t, int n)
        {
            var edits = new List<Edit>();
            int count = 0;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] == '\r' || t[i] == '\v') count = 0;
                if (t[i] == Blank && count < n) count++;                     // 全角空白も1字分を占める
                int len = ParentLength(t, i);
                if (len == 0) continue;
                if (count == n) { edits.Add(new Edit(BreakPosition(t, i), 0, "\v")); count = 0; }
                count++;
                i += len - 1;
            }
            return edits;
        }

        /// <summary>改行を取る。列の頭を空けるための空白は、改行と一緒に取る。</summary>
        public static List<Edit> RemoveBreaks(string t)
        {
            var edits = new List<Edit>();
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] != '\v') continue;
                int e = i + 1;
                while (e < t.Length && t[e] == Blank) e++;
                edits.Add(new Edit(i, e - i, ""));
                i = e - 1;
            }
            return edits;
        }

        // ---- 改行と空白を入れる ----

        public const char Blank = '　';      // 全角空白。フォントでの送りが親字と同じなので、並びが崩れない
        static bool IsBlank(char c) { return c == Blank || c == ' ' || c == '\u00A0' || c >= '\u2000' && c <= '\u200A' || c == '\u202F'; }

        /// <summary>
        /// 改行や空白を入れてよい位置。漢字と、それに付く仮名・返り点・句読点の間なら、まとまりの後ろへ（back なら前へ）ずらす。
        /// 開き括弧は、後ろの漢字と離さない。
        /// </summary>
        public static int Cut(string t, int caret, bool back = false)
        {
            caret = Math.Max(0, Math.Min(caret, t.Length));
            for (int i = caret - 1; i >= 0; i--)
            {
                if (ParentLength(t, i) == 0) continue;
                var c = Scan(t, i);
                if (c.End > caret) caret = back ? c.Start : c.End;
                break;
            }
            return BreakPosition(t, caret);
        }

        /// <summary>改行で始まる列のうち、範囲にかかるものの頭（文字のない列は除く）。</summary>
        public static List<int> Heads(string t, int from, int to)
        {
            var list = new List<int>();
            for (int i = 0; i < t.Length; i++)
            {
                if (i > 0 && t[i - 1] != '\v' && t[i - 1] != '\r') continue;
                int e = i;
                while (e < t.Length && t[e] != '\v' && t[e] != '\r' && t[e] != '\a') e++;
                if (e > i && i < to && e > from) list.Add(i);
            }
            return list;
        }

        /// <summary>
        /// 並びを崩す空白を直す。半角などの空白は全角にする（縦書きでは横倒しの幅になり、升目がずれる）。
        /// 漢字とその仮名・返り点・句読点の間に入った空白は、まとまりの後ろへ移す（仮名は前の字に重ねて置かれるため）。
        /// </summary>
        public static List<Edit> FixBlanks(string t)
        {
            var edits = new List<Edit>();
            for (int i = 0; i < t.Length; i++)
            {
                if (!IsBlank(t[i])) continue;
                int f = i;                                                    // 前の漢字に付く字がここから先にあれば、その終わり
                if (Belongs(t, i)) for (int k = i; k < t.Length && (Follows(t[k]) || IsBlank(t[k])); k++) if (!IsBlank(t[k])) f = k + 1;
                int moved = 0;
                for (int k = i; k < f; k++) if (IsBlank(t[k])) { edits.Add(new Edit(k, 1, "")); moved++; }
                if (moved > 0) { edits.Add(new Edit(f, 0, new string(Blank, moved))); i = f - 1; continue; }
                if (t[i] != Blank) edits.Add(new Edit(i, 1, Blank.ToString()));
            }
            return edits;
        }
        static bool Small(char c) { return IsKana(c) || c == Colon || c == Raise || Folds.IndexOf(c) >= 0 || c == '＊' || c == Goufu || IsKaeri(c); }
        static bool Follows(char c) { return Small(c) || Kuto.IndexOf(c) >= 0 || Closes.IndexOf(c) >= 0; }
        /// <summary>別の書体だと並びが崩れる字か。空白、仮名、返り点、それらの付いた漢字。見出しの英字や、何も付かない漢字は、別の書体でもよい。</summary>
        public static bool NeedsFont(string t, int i)
        {
            if (IsBlank(t[i])) return true;
            if (ParentLength(t, i) == 0) return Small(t[i]) && Belongs(t, i);
            var c = Scan(t, i);
            for (int k = c.BodyEnd; k < c.End; k++) if (Small(t[k])) return true;
            return false;
        }
        /// <summary>位置 i のすぐ前が、漢字かそれに付く字か。</summary>
        static bool Belongs(string t, int i)
        {
            for (int k = i - 1; k >= 0; k--) if (ParentLength(t, k) > 0) return Scan(t, k).End >= i;
            return false;
        }

        /// <summary>改行と空白を取る。</summary>
        public static List<Edit> RemoveBlanks(string t, int from, int to)
        {
            var edits = new List<Edit>();
            for (int i = from; i < to && i < t.Length; i++) if (t[i] == '\v' || IsBlank(t[i])) edits.Add(new Edit(i, 1, ""));
            return edits;
        }

        /// <summary>2つの文字列の違う部分だけの置き換え。下線など、変わらない部分の書式を残すため。</summary>
        public static Edit Difference(string a, string b)
        {
            int s = 0, e = 0, min = Math.Min(a.Length, b.Length);
            while (s < min && a[s] == b[s]) s++;
            while (e < min - s && a[a.Length - 1 - e] == b[b.Length - 1 - e]) e++;
            return new Edit(s, a.Length - s - e, b.Substring(s, b.Length - s - e));
        }
    }

    /// <summary>枠の寸法。フォントの送り（文字サイズの24/14倍）と、列末に要る余白（8/14倍）から計算する。単位はpt。</summary>
    public static class Geometry
    {
        public const double Mm = 72 / 25.4, Pad = 4;
        // 列の間隔（14ptのとき）。せまい・ひろいは、それぞれ令和7年度・令和8年度の本文の実測。もっとひろいは、書き込みの場所を取るとき
        public static readonly double[] Pitches = { 36.3, 40, 46.66, 56 };
        public static readonly string[] PitchNames = { "せまい（令和7年度の本文）", "標準", "ひろい（令和8年度の本文）", "もっとひろい（書き込み用）" };
        public const double Tight = 28;      // これより狭いと、送り仮名が隣の列の字に重なる
        public static double Step(double size) { return size * 24 / 14; }

        public static double Column(double size, double pitch) { return Math.Round(size * pitch / 14 * 20) / 20; }
        // Wordは、枠の端から出た字を切り落とす（テキストボックスは上が枠線・右が余白の内側、表のマスは上が余白の内側・右が枠線）。
        // 列の頭の設問記号は親字の上端から11.5pt上へ、注番号の外の線は親字の中心から24pt右へ出る（14ptのとき）ので、その場所を取る
        public const double Above = 11.5, Beside = 24;
        public static double TopRoom(double size) { return size * (Above + .5) / 14; }
        public static double SideRoom(double size, double pitch) { return size * Math.Max(0, Beside + .5 - pitch / 2) / 14; }
        public static double Height(double size, int chars) { return size * (24 * chars + 8) / 14 + TopRoom(size) + 2 * Pad; }
        public static double Width(double size, int cols, double pitch) { return cols * Column(size, pitch) + SideRoom(size, pitch) + 2 * Pad; }

        /// <summary>高さ h・幅 w の枠に chars 字×cols 列が入る最大の文字サイズ（0.5pt刻み）。</summary>
        public static double FitSize(double h, double w, int chars, int cols, double pitch)
        {
            double s = Math.Min((h - 2 * Pad) / (Height(14, chars) - 2 * Pad), (w - 2 * Pad) / (pitch * cols + SideRoom(14, pitch))) * 14;
            return Math.Max(5, Math.Min(72, Math.Floor(s * 2 + 1e-6) / 2));
        }

        /// <summary>高さ h の枠の1列に、文字サイズ size で入る親字の数。</summary>
        public static int Chars(double h, double size) { return Math.Max(1, (int)Math.Floor(((h - 2 * Pad - TopRoom(size)) * 14 / size - 8) / 24 + 1e-6)); }
        public static int Columns(double w, double size, double pitch) { return Math.Max(1, (int)Math.Floor((w - 2 * Pad - SideRoom(size, pitch)) / Column(size, pitch) + 1e-6)); }
    }
}
