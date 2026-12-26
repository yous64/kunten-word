// 枠の設定画面、横書きの欄で訓点の文字を打つ画面、白文と書き下し文を取り込む画面。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Kunten
{
    /// <summary>枠の型。</summary>
    public sealed class Preset
    {
        public string Name; public double Size; public int Chars, Cols;
        public override string ToString() { return Name; }
        public static readonly Preset[] All =
        {
            new Preset { Name = "一行の引用（12pt・10字）", Size = 12, Chars = 10, Cols = 1 },
            new Preset { Name = "短い引用（12pt・12字×3列）", Size = 12, Chars = 12, Cols = 3 },
            new Preset { Name = "短い問題文（12pt・18字×6列）", Size = 12, Chars = 18, Cols = 6 },
            new Preset { Name = "本文 B5・共通テスト型（14pt・22字×9列）", Size = 14, Chars = 22, Cols = 9 },
            new Preset { Name = "本文 A4（14pt・26字×10列）", Size = 14, Chars = 26, Cols = 10 },
            new Preset { Name = "自分で決める", Size = 0 },
        };
    }

    public sealed class FrameDialog : Form
    {
        readonly ComboBox preset = Drop(), font = Drop(), pitch = Drop(), wrap = Drop();
        readonly RadioButton box = Radio("テキストボックス"), cell = Radio("表1マス"), here = Radio("今カーソルのある枠に合わせる");
        readonly RadioButton byText = Radio("文字サイズと字数から、枠の大きさを決める"), bySize = Radio("枠の大きさから、文字サイズを決める");
        readonly NumericUpDown size = Num(5, 72, 0.5m, 1), chars = Num(1, 60, 1, 0), cols = Num(1, 40, 1, 0), h = Num(8, 400, 1, 1), w = Num(8, 400, 1, 1);
        readonly CheckBox border = Tick("枠線を付ける"), take = Tick("選んでいる文章を枠へ移す"), fit = Tick("今の文章が全部入る、最大の文字サイズにする"), breaks = Tick("1列の字数で改行を入れる");
        readonly Label note = new Label { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(60, 70, 90) };
        readonly Panel view = new Panel { Width = 190, Height = 300, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        readonly Holder holder;
        readonly double areaW, areaH;
        bool busy;
        public FrameSpec Spec { get; private set; }

        static ComboBox Drop() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 285 }; }
        static RadioButton Radio(string t) { return new RadioButton { Text = t, AutoSize = true, Margin = new Padding(3, 1, 8, 1) }; }
        static CheckBox Tick(string t) { return new CheckBox { Text = t, AutoSize = true, Margin = new Padding(3, 1, 3, 1) }; }
        static NumericUpDown Num(decimal min, decimal max, decimal step, int places)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = places, Width = 62, TextAlign = HorizontalAlignment.Right };
        }

        public FrameDialog(Holder holder, bool useHolder, bool hasSelection, string startFont, double areaW, double areaH)
        {
            this.holder = holder; this.areaW = areaW; this.areaH = areaH;
            Text = "訓点の枠"; Font = new Font("Yu Gothic UI", 9.5f); AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(10);

            var left = Column();
            left.Controls.Add(Group("場所", Column(Row(box, cell), here)));
            left.Controls.Add(Group("型", Column(preset, Row(Cap("書体"), font))));
            left.Controls.Add(Group("大きさ", Column(byText, Row(Cap("文字"), size, Cap("pt　1列"), chars, Cap("字 ×"), cols, Cap("列")),
                bySize, Row(Cap("たて"), h, Cap("mm　よこ"), w, Cap("mm")), Row(Cap("列の間"), pitch))));
            left.Controls.Add(Group("ほか", Column(Row(border, take), Row(Cap("まわりの文字"), wrap), fit, breaks)));
            var ok = new Button { Text = "入れる", DialogResult = DialogResult.OK, Width = 96, Height = 30 };
            var no = new Button { Text = "やめる", DialogResult = DialogResult.Cancel, Width = 96, Height = 30 };
            var right = Column(new Label { Text = "できあがりの形", AutoSize = true }, view, new Panel { Width = 190, Height = 118, Controls = { note } }, Row(ok, no));
            var all = Row(left, right);
            Controls.Add(all);
            AcceptButton = ok; CancelButton = no;

            preset.Items.AddRange(Preset.All); font.Items.AddRange(new object[] { WordOps.Mincho, WordOps.Gothic });
            pitch.Items.AddRange(Geometry.PitchNames); wrap.Items.AddRange(new object[] { "上下に避ける", "横にも回り込む", "避けない（重ねる）" });
            font.SelectedItem = startFont == WordOps.Gothic ? WordOps.Gothic : WordOps.Mincho; pitch.SelectedIndex = 1; wrap.SelectedIndex = 0; border.Checked = true;
            here.Enabled = holder != null; take.Enabled = hasSelection; take.Checked = hasSelection;
            byText.Checked = true;
            bool inBox = holder != null && holder.Shape != null;
            if (holder != null) here.Text = "今カーソルのある" + holder.Name + "に合わせる";
            if (inBox) box.Enabled = cell.Enabled = false;
            if (holder != null && (useHolder || inBox)) here.Checked = true; else box.Checked = true;
            preset.SelectedIndex = 1; Load1();
            if (here.Checked) FromHolder();

            EventHandler change = (s, e) => Sync(s);
            foreach (var r in new[] { box, cell, here, byText, bySize }) r.CheckedChanged += change;
            foreach (var n in new[] { size, chars, cols, h, w }) n.ValueChanged += change;
            foreach (var c in new[] { preset, font, pitch }) c.SelectedIndexChanged += change;
            fit.CheckedChanged += change;
            view.Paint += (s, e) => Preview(e.Graphics);
            FormClosing += (s, e) => { if (DialogResult == DialogResult.OK) Spec = Read(); };
            Sync(null);
        }

        static Label Cap(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 0, 0) }; }
        static FlowLayoutPanel Flow(FlowDirection d, Control[] c)
        {
            var p = new FlowLayoutPanel { FlowDirection = d, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            p.Controls.AddRange(c);
            return p;
        }
        static FlowLayoutPanel Row(params Control[] c) { return Flow(FlowDirection.LeftToRight, c); }
        static FlowLayoutPanel Column(params Control[] c) { return Flow(FlowDirection.TopDown, c); }
        static GroupBox Group(string title, Control inner)
        {
            var g = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(3, 2, 8, 4), Padding = new Padding(8, 4, 8, 6), MinimumSize = new Size(372, 0) };
            inner.Dock = DockStyle.Fill; g.Controls.Add(inner);
            return g;
        }

        void Load1()
        {
            var p = (Preset)preset.SelectedItem;
            if (p.Size > 0) { size.Value = (decimal)p.Size; chars.Value = p.Chars; cols.Value = p.Cols; }
        }

        /// <summary>今ある枠の大きさを読み、今の文字サイズで入る字数と列数を出発点にする。</summary>
        void FromHolder()
        {
            busy = true;
            preset.SelectedIndex = preset.Items.Count - 1;
            bySize.Checked = true; fit.Checked = ((string)holder.Range.Text).Trim('\r', '\a').Length > 0;
            if (holder.H > 0) h.Value = Clip(h, holder.H / Geometry.Mm); else h.Value = 60;
            w.Value = Clip(w, holder.W / Geometry.Mm);
            double s = (double)holder.Range.Font.Size;
            if (s > 72) s = 12;
            chars.Value = Clip(chars, Geometry.Chars((double)h.Value * Geometry.Mm, s)); cols.Value = Clip(cols, Geometry.Columns((double)w.Value * Geometry.Mm, s, Pitch));
            busy = false;
        }
        static decimal Clip(NumericUpDown n, double v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)Math.Round(v, n.DecimalPlaces))); }
        double Pitch { get { return Geometry.Pitches[Math.Max(0, pitch.SelectedIndex)]; } }

        FrameSpec Read()
        {
            var f = new FrameSpec
            {
                Place = here.Checked ? "今" : cell.Checked ? "表" : "箱", Font = (string)font.SelectedItem, Size = (double)size.Value, Pitch = Pitch,
                Chars = (int)chars.Value, Cols = (int)cols.Value, BySize = bySize.Checked, H = (double)h.Value * Geometry.Mm, W = (double)w.Value * Geometry.Mm,
                FitText = fit.Checked && fit.Enabled, Break = breaks.Checked && breaks.Enabled, Border = border.Checked, Wrap = new[] { 4, 0, 3 }[wrap.SelectedIndex], TakeSelection = take.Checked && take.Enabled,
            };
            // 今ある枠の大きさを変えていなければ、mmに丸める前の値を使う
            if (f.Place == "今" && f.BySize)
            {
                if (holder.H > 0 && h.Value == Clip(h, holder.H / Geometry.Mm)) f.H = holder.H;
                if (w.Value == Clip(w, holder.W / Geometry.Mm)) f.W = holder.W;
            }
            return f;
        }

        void Sync(object from)
        {
            if (busy) return;
            busy = true;
            if (from == here && here.Checked) { busy = false; FromHolder(); busy = true; }
            if (from == preset) { Load1(); if (preset.SelectedIndex < preset.Items.Count - 1) byText.Checked = true; }
            else if (from == size || from == chars || from == cols || from == h || from == w) preset.SelectedIndex = preset.Items.Count - 1;
            if (from == cell && take.Enabled == false) { }
            size.Enabled = byText.Checked; h.Enabled = w.Enabled = bySize.Checked;
            border.Enabled = wrap.Enabled = !here.Checked; wrap.Enabled &= box.Checked;
            take.Enabled = take.Checked || take.Enabled; if (here.Checked) take.Enabled = false;
            bool text = here.Checked && ((string)holder.Range.Text).Trim('\r', '\a').Length > 0 || take.Enabled && take.Checked;
            fit.Enabled = text && bySize.Checked; breaks.Enabled = text;
            if (byText.Checked)
            {
                h.Value = Clip(h, Geometry.Height((double)size.Value, (int)chars.Value) / Geometry.Mm);
                w.Value = Clip(w, Geometry.Width((double)size.Value, (int)cols.Value, Pitch) / Geometry.Mm);
            }
            else size.Value = Clip(size, Geometry.FitSize((double)h.Value * Geometry.Mm, (double)w.Value * Geometry.Mm, (int)chars.Value, (int)cols.Value, Pitch));
            AcceptButton.GetType(); ((Button)AcceptButton).Text = here.Checked ? "合わせる" : "入れる";
            string s = string.Format("たて {0} mm × よこ {1} mm\n文字 {2} pt、1列 {3} 字、{4} 列", h.Value, w.Value, size.Value, chars.Value, cols.Value);
            if (fit.Enabled && fit.Checked) s += "\n文字サイズは、入れた後に文章の長さに合わせて決まります。";
            else s += "\n4字以上の仮名がある列は、1字少なくなることがあります。";
            bool over = !here.Checked && ((double)w.Value * Geometry.Mm > areaW + 1 || (double)h.Value * Geometry.Mm > areaH + 1);
            if (over) s += "\n※ 用紙の本文の範囲をはみ出します。";
            note.ForeColor = over ? Color.Firebrick : Color.FromArgb(60, 70, 90);
            note.Text = s;
            busy = false;
            view.Invalidate();
        }

        void Preview(Graphics g)
        {
            double fh = (double)h.Value * Geometry.Mm, fw = (double)w.Value * Geometry.Mm, s = (double)size.Value;
            double k = Math.Min((view.ClientSize.Width - 16) / fw, (view.ClientSize.Height - 16) / fh);
            float x0 = (float)((view.ClientSize.Width - fw * k) / 2), y0 = (float)((view.ClientSize.Height - fh * k) / 2);
            using (var p = new Pen(border.Checked || here.Checked ? Color.Black : Color.LightGray)) g.DrawRectangle(p, x0, y0, (float)(fw * k), (float)(fh * k));
            double col = Geometry.Column(s, Pitch), step = s * 24 / 14;
            using (var body = new SolidBrush(Color.FromArgb(150, 160, 175))) using (var kana = new SolidBrush(Color.FromArgb(205, 212, 222)))
                for (int c = 0; c < (int)cols.Value; c++) for (int r = 0; r < (int)chars.Value; r++)
                    {
                        double x = fw - Geometry.Pad - Geometry.SideRoom(s, Pitch) - col * (c + .5) - s / 2, y = Geometry.Pad + Geometry.TopRoom(s) + step * r;
                        g.FillRectangle(body, x0 + (float)(x * k), y0 + (float)(y * k), Math.Max(1, (float)(s * k)), Math.Max(1, (float)(s * k)));
                        g.FillRectangle(kana, x0 + (float)((x + s * 1.02) * k), y0 + (float)((y + s * .5) * k), Math.Max(1, (float)(s * .4 * k)), Math.Max(1, (float)(s * .85 * k)));
                    }
        }
    }

    /// <summary>
    /// 横書きの普通の欄で、訓点の文字列を打つ画面。変換中の字が送り仮名と重ならない。
    /// 選んだ文章があれば、それを直す画面になる。
    /// </summary>
    public sealed class TextDialog : Form
    {
        readonly TextBox text = new TextBox { Multiline = true, AcceptsReturn = true, HideSelection = false, ScrollBars = ScrollBars.Vertical, Width = 620, Height = 190, Font = new Font("ＭＳ 明朝", 17) };
        readonly Label next = new Label { AutoSize = true, ForeColor = Color.FromArgb(60, 70, 90), Margin = new Padding(6, 9, 0, 0) };
        public string Result { get { return text.Text.Replace("\r\n", "\r"); } }

        public TextDialog(string start)
        {
            Text = start == "" ? "文字で打つ" : "選んだ文章を文字で直す";
            Font = new Font("Yu Gothic UI", 9.5f); AutoScaleMode = AutoScaleMode.Font; Padding = new Padding(10); KeyPreview = true;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            text.Text = start.Replace("\r", "\r\n").Replace("\v", "\r\n");
            text.SelectionStart = text.TextLength;

            var marks = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(630, 0), Margin = new Padding(0, 4, 0, 4) };
            foreach (var c in Choice.All)
            {
                if (c == null) continue;
                var choice = c;
                var b = new Button { Text = c.Face, Width = c.Face.Length > 1 ? 46 : 36, Height = 34, Margin = new Padding(1), Font = new Font("Yu Gothic UI", 11, FontStyle.Bold), TabStop = false };
                b.Click += (s, e) => { Kaeri(choice.Mark); text.Focus(); };
                marks.Controls.Add(b);
            }
            var kana = new Button { Text = "送り仮名にする (F3)", AutoSize = true, Height = 32, TabStop = false };
            kana.Click += (s, e) => { Kana(); text.Focus(); };
            var symbols = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            symbols.Controls.Add(kana);
            foreach (var pair in Symbols.All)
            {
                var sym = pair;
                var b = new Button { Text = sym[1] + " " + sym[0], AutoSize = true, Height = 32, Margin = new Padding(1, 3, 1, 3), TabStop = false };
                b.Click += (s, e) => { text.Paste(sym[0]); text.Focus(); };
                symbols.Controls.Add(b);
            }
            var ok = new Button { Text = start == "" ? "入れる" : "直す", DialogResult = DialogResult.OK, Width = 100, Height = 32 };
            var no = new Button { Text = "やめる", DialogResult = DialogResult.Cancel, Width = 100, Height = 32 };
            var end = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
            end.Controls.AddRange(new Control[] { ok, no, next });
            var all = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
            all.Controls.AddRange(new Control[] { new Label { AutoSize = true, Text = "漢字・送り仮名（カタカナ）・読み仮名（ひらがな）を続けて打ちます。小さくする必要はありません。" }, text, marks, symbols, end });
            Controls.Add(all);
            CancelButton = no;
            text.TextChanged += (s, e) => Hint(); text.KeyUp += (s, e) => Hint(); text.MouseUp += (s, e) => Hint();
            Hint();
        }

        void Hint()
        {
            var c = Rules.Find(text.Text, text.SelectionStart);
            string e = c == null ? "" : Rules.Expected(text.Text, c.Start);
            next.Text = e == "" ? "" : "まだ返っていない点があります。次は " + e.Replace("㆒", "一").Replace("㆓", "二").Replace("㆔", "三").Replace("㆖", "・上").Replace("㆗", "中").Replace("㆙", "甲").Replace("㆚", "乙").Replace("㆛", "丙").Replace("㆝", "天").Replace("㆞", "地");
        }

        void Replace(List<Edit> edits)
        {
            if (edits.Count == 0) return;
            int caret = text.SelectionStart + text.SelectionLength, at = caret;
            foreach (var e in edits) at = e.Start <= caret ? e.Caret(at) : at;
            text.Text = Edit.Apply(text.Text, edits);
            text.SelectionStart = Math.Min(at, text.TextLength); text.SelectionLength = 0;
            text.ScrollToCaret();
        }

        public void Kaeri(string mark)
        {
            var c = Rules.Find(text.Text, text.SelectionStart + text.SelectionLength);
            if (c == null) { System.Media.SystemSounds.Beep.Play(); return; }
            Replace(new List<Edit> { mark == "㆐" ? Rules.ToggleGoufu(text.Text, c) : Rules.SetKaeri(text.Text, c, mark) });
        }
        void Kana() { Replace(Rules.Okuri(text.Text, text.SelectionStart, text.SelectionStart + text.SelectionLength)); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.F3) { Kana(); return true; }
            if (k == Keys.F2)
            {
                var c = Rules.Find(text.Text, text.SelectionStart);
                if (c == null) { System.Media.SystemSounds.Beep.Play(); return true; }
                var at = text.PointToScreen(text.GetPositionFromCharIndex(Math.Max(0, text.SelectionStart - 1)));
                var box = new Box(Kaeri, null);
                box.Popup(Handle, new Point(at.X + 160, at.Y + 60), Rectangle.Empty, Rules.Expected(text.Text, c.Start), true);
                return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); text.Focus(); }
    }

    /// <summary>
    /// 白文と書き下し文を取り込む画面。打つか貼ると、少し待ってから変換し、返り点と仮名の付いた文字列を見せる。
    /// 変換はこのPCの中だけで行う。読み仮名を外部のAIに頼むときも、頼む文をクリップボードに置くだけで、送信はしない。
    /// </summary>
    public sealed class ImportDialog : Form
    {
        const int Wide = 400;
        readonly TextBox plain = Edit(92), read = Edit(150), made = Edit(150), notes = Edit(96);
        readonly Label state = new Label { AutoSize = false, Width = Wide, Height = 34, ForeColor = Color.FromArgb(60, 70, 90) };
        readonly RadioButton here = new RadioButton { Text = "カーソルの所", AutoSize = true }, box = new RadioButton { Text = "新しい枠", AutoSize = true }, cell = new RadioButton { Text = "新しい表1マス", AutoSize = true };
        readonly ComboBox face = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 126 }, pitch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        readonly NumericUpDown size = new NumericUpDown { Minimum = 5, Maximum = 72, DecimalPlaces = 1, Increment = 0.5m, Width = 58 }, chars = new NumericUpDown { Minimum = 3, Maximum = 60, Width = 50 };
        readonly Button ok = new Button { Text = "入れる", DialogResult = DialogResult.OK, Width = 110, Height = 32, Enabled = false };
        readonly Button again = new Button { Text = "作り直す", AutoSize = true, Height = 28, Visible = false };
        readonly Timer wait = new Timer { Interval = 500 };
        int turn;                      // 何回目の変換か。古い変換の答えは捨てる
        bool edited, setting;          // 結果を手で直したか

        public string Result { get { return made.Text; } }
        public FrameSpec Spec { get; private set; }

        static TextBox Edit(int height)
        {
            return new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Width = Wide, Height = height, Font = new Font("ＭＳ 明朝", 13), Margin = new Padding(3, 2, 3, 6) };
        }
        static Label Head(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(1, 4, 0, 0), Font = new Font("Yu Gothic UI", 9.5f, FontStyle.Bold) }; }
        static Label Say(string t) { return new Label { Text = t, AutoSize = true, MaximumSize = new Size(Wide, 0), ForeColor = Color.FromArgb(90, 98, 112), Margin = new Padding(1, 0, 0, 2) }; }
        static Label Cap(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 0, 0) }; }
        static FlowLayoutPanel Flow(FlowDirection d, params Control[] c)
        {
            var p = new FlowLayoutPanel { FlowDirection = d, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            p.Controls.AddRange(c);
            return p;
        }

        /// <summary>canHere はカーソルの所に入れられるか、hereFirst はそれを初めに選んでおくか、maxChars は用紙に入る1列の字数（14ptのとき）。</summary>
        public ImportDialog(string startPlain, string startRead, bool canHere, bool hereFirst, string startFont, int maxChars)
        {
            Text = "取り込み"; Font = new Font("Yu Gothic UI", 9.5f); AutoScaleMode = AutoScaleMode.Font; Padding = new Padding(10);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            notes.ReadOnly = true; notes.Font = new Font("Yu Gothic UI", 9.5f); notes.BackColor = Color.FromArgb(250, 250, 244); notes.TabStop = false;

            var copy = new Button { Text = "頼む文をコピー", AutoSize = true, Height = 30 };
            var paste = new Button { Text = "AIの答えを貼り付け", AutoSize = true, Height = 30 };
            copy.Click += (s, e) => Copy(); paste.Click += (s, e) => PasteAnswer(); again.Click += (s, e) => { edited = false; Start(); };
            var left = Flow(FlowDirection.TopDown, Head("1. 白文"), plain,
                Head("2. 書き下し文"), Say("読み仮名は、漢字の後に「窃（ひそ）かに」のように書くと付きます。改行は白文に合わせます。"), read,
                Head("読み仮名をAIに頼むとき（なくても使えます）"), Say("このアドインは何も送信しません。コピーした文を、お使いのAIの画面に自分で貼り、答えをコピーして戻します。外に出せない試験問題などでは使わないでください。"),
                Flow(FlowDirection.LeftToRight, copy, paste));
            var right = Flow(FlowDirection.TopDown, Head("3. できた文（ここで直せます。入れた後も直せます）"), made, Flow(FlowDirection.LeftToRight, state), again,
                Head("確かめる所"), notes, Head("4. 入れる所"), Flow(FlowDirection.LeftToRight, here, box, cell),
                Flow(FlowDirection.LeftToRight, Cap("書体"), face, Cap("文字"), size, Cap("pt　1列"), chars, Cap("字")), Flow(FlowDirection.LeftToRight, Cap("行の間隔"), pitch));
            right.Margin = new Padding(14, 0, 0, 0); state.Margin = new Padding(1, 0, 0, 0);
            var no = new Button { Text = "やめる", DialogResult = DialogResult.Cancel, Width = 110, Height = 32 };
            var foot = Flow(FlowDirection.LeftToRight, ok, no); foot.Margin = new Padding(0, 8, 0, 0); foot.Anchor = AnchorStyles.Right;
            Controls.Add(Flow(FlowDirection.TopDown, Flow(FlowDirection.LeftToRight, left, right), foot));
            CancelButton = no;

            face.Items.AddRange(new object[] { WordOps.Mincho, WordOps.Gothic }); face.SelectedItem = startFont == WordOps.Gothic ? WordOps.Gothic : WordOps.Mincho;
            pitch.Items.AddRange(Geometry.PitchNames); pitch.SelectedIndex = 1;
            size.Value = 14; chars.Value = Math.Max(3, Math.Min(22, maxChars));
            here.Enabled = canHere; here.Checked = canHere && hereFirst; box.Checked = !here.Checked;
            EventHandler place = (s, e) => { foreach (var c in new Control[] { face, size, chars, pitch }) c.Enabled = !here.Checked; };
            here.CheckedChanged += place; place(null, null);

            wait.Tick += (s, e) => { wait.Stop(); Start(); };
            EventHandler typed = (s, e) => { if (!edited) { wait.Stop(); wait.Start(); } else again.Visible = true; };
            plain.TextChanged += typed; read.TextChanged += typed;
            made.TextChanged += (s, e) => { ok.Enabled = made.Text.Trim() != ""; if (!setting) edited = made.Text.Trim() != ""; };
            FormClosing += (s, e) =>
            {
                wait.Stop();
                Spec = new FrameSpec { Place = here.Checked ? "今" : cell.Checked ? "表" : "箱", Font = (string)face.SelectedItem, Size = (double)size.Value, Pitch = Geometry.Pitches[pitch.SelectedIndex], Chars = (int)chars.Value };
            };
            plain.Text = startPlain; read.Text = startRead; plain.Select(plain.TextLength, 0);
            if (startPlain == "" && startRead == "") Say2("白文と書き下し文を入れると、ここに結果が出ます。", "");
        }

        void Say2(string s, string more) { state.Text = s; notes.Text = more; }

        /// <summary>別の処理の流れで変換する。長い文で時間がかかっても、打つ手は止まらない。</summary>
        void Start()
        {
            string a = plain.Text, b = read.Text;
            int me = ++turn;
            again.Visible = false;
            if (a.Trim() == "") { setting = true; made.Text = ""; setting = false; Say2("白文と書き下し文を入れると、ここに結果が出ます。", ""); return; }
            state.Text = "変換しています…";
            System.Threading.ThreadPool.QueueUserWorkItem(x =>
            {
                Importer.Result got = null; string failed = "";
                try { got = Importer.Convert(a, b); } catch (Exception e) { failed = e.Message; }
                try { BeginInvoke((Action)(() => { if (me == turn) Show(got, failed); })); } catch (InvalidOperationException) { }      // 画面を閉じた後
            });
        }

        void Show(Importer.Result r, string failed)
        {
            if (r == null) { Say2("変換できませんでした。", failed); return; }
            setting = true; made.Text = r.Text.Replace("\r", "\r\n"); setting = false;
            if (r.Text == "" || r.Kaeri + r.Okuri == 0 && r.Notes.Count > 0) { Say2(read.Text.Trim() == "" ? "書き下し文を入れてください。なければ、左下の「頼む文をコピー」でAIに頼めます。" : "変換できませんでした。", string.Join("\r\n", r.Notes.ToArray())); return; }
            Say2(string.Format("返り点 {0} か所、送り仮名 {1} か所、読み仮名 {2} か所。\n{3}", r.Kaeri, r.Okuri, r.Yomi, r.SameOrder ? "返り点のとおりに読むと、書き下し文と同じ順になります。" : "返り点のとおりに読んでも、書き下し文の順になりません。"),
                r.Notes.Count == 0 ? "とくにありません。" : "・" + string.Join("\r\n・", r.Notes.ToArray()));
        }

        void Copy()
        {
            if (plain.Text.Trim() == "") { state.Text = "先に白文を入れてください。"; return; }
            try { Clipboard.SetText(Importer.Prompt(plain.Text, read.Text)); state.Text = "コピーしました。AIの画面に貼って、答えをコピーしてから「AIの答えを貼り付け」を押してください。"; }
            catch (System.Runtime.InteropServices.ExternalException) { state.Text = "コピーできませんでした。もう一度押してください。"; }
        }

        void PasteAnswer()
        {
            string answer = "";
            try { answer = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException) { }
            Answer(answer);
        }

        /// <summary>AIの答えを書き下し文の欄に反映する。元の書き下し文があれば、読み仮名だけを受け取る。</summary>
        public void Answer(string answer)
        {
            if (answer.Trim() == "" || answer.Trim() == Importer.Prompt(plain.Text, read.Text).Trim()) { state.Text = "クリップボードに答えがありません。AIの答えをコピーしてから押してください。"; return; }
            string note;
            string merged = Importer.Merge(read.Text, answer, out note);
            if (note.StartsWith("答えが")) { state.Text = note; return; }
            if (merged == read.Text) { state.Text = "答えに読み仮名が見つかりませんでした。「窃（ひそ）かに」のような形か確かめてください。"; return; }
            read.Text = merged; edited = false;
            wait.Stop(); Start();
            if (note != "") state.Text = note;
        }

        protected override void Dispose(bool all) { if (all) wait.Dispose(); base.Dispose(all); }
    }

    public static class Symbols
    {
        /// <summary>記号、名前、説明。</summary>
        public static readonly string[][] All =
        {
            new[] { "：", "読みと送りの間", "「窃ひそ：かに」のように打つと、「：」の後が送り仮名になります。" },
            new[] { "／", "2列に折る", "「争さう／すること」のように打つと、「／」の後が内側の列になります。" },
            new[] { "＼", "左の読み", "再読文字に使います。「未ダ＼ル」の「ル」が左側に出ます。" },
            new[] { "＾", "仮名を少し上げる", "送り仮名3字か2列折りの後に付けると、仮名が上がります（2つ続けるとさらに上がる）。次の字の仮名とくっつくときに使います。" },
            new[] { "＊", "注番号", "後に全角の数字を続けると「（注１）」になります。" },
        };
    }
}
