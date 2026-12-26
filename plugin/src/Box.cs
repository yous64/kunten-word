// 返り点の候補と、読み仮名・送り仮名の欄を出す半透明のボックス。文書には何も足さない別の窓なので、保存や印刷には出ない。
// 訓点の文字をクリックしたときと、F2を押したときだけ出す。クリックで出したときは入力の邪魔にならないよう、ボックスにカーソルを移さない。
// 仮名の欄をクリックしたとき（F2の箱では Tab）だけ、ボックスを前に出して字を打てるようにする。
// F2で出したときは、日本語入力に字を取られないようボックスを前に出し、キー1つで選べるようにする。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Kunten
{
    public sealed class Choice
    {
        public readonly string Mark, Face, Name; public readonly Keys Key; public readonly string KeyName;
        Choice(string mark, string face, Keys key, string keyName, string name) { Mark = mark; Face = face; Key = key; KeyName = keyName; Name = name; }

        /// <summary>候補。並びはボックスの見た目のとおり（1段6個）。先頭の2段がよく使うもの。</summary>
        public static readonly Choice[] All =
        {
            new Choice("㆑", "レ", Keys.R, "R", "レ点"), new Choice("㆒", "一", Keys.D1, "1", "一点"), new Choice("㆓", "二", Keys.D2, "2", "二点"),
            new Choice("㆔", "三", Keys.D3, "3", "三点"), new Choice("㆒㆑", "一レ", Keys.Q, "Q", "一レ点"), new Choice("", "消す", Keys.D0, "0", "返り点を消す"),
            new Choice("㆖", "上", Keys.J, "J", "上点"), new Choice("㆗", "中", Keys.C, "C", "中点"), new Choice("㆘", "下", Keys.G, "G", "下点"),
            new Choice("㆕", "四", Keys.D4, "4", "四点"), new Choice("㆖㆑", "上レ", Keys.W, "W", "上レ点"), new Choice("㆐", "合符", Keys.L, "L", "熟語をつなぐ線"),
            new Choice("㆙", "甲", Keys.K, "K", "甲点"), new Choice("㆚", "乙", Keys.O, "O", "乙点"), new Choice("㆛", "丙", Keys.H, "H", "丙点"),
            new Choice("㆜", "丁", Keys.T, "T", "丁点"), new Choice("㆙㆑", "甲レ", Keys.E, "E", "甲レ点"), null,
            new Choice("㆝", "天", Keys.A, "A", "天点"), new Choice("㆞", "地", Keys.S, "S", "地点"), new Choice("㆟", "人", Keys.D, "D", "人点"),
            null, new Choice("㆝㆑", "天レ", Keys.F, "F", "天レ点"), null,
        };
        public const int Columns = 6;
    }

    public sealed class Box : Form
    {
        readonly Action<string> choose;
        readonly Timer timer = new Timer { Interval = 250 };
        string expected = "";
        bool keys, wide;
        int hover = -1, idle;
        IntPtr owner;                    // この窓（Word）の手前に出し、一緒に隠れるようにする
        float scale = 1;

        // 仮名の欄。give(読み, 送り, 決めたか)。決めたかは、Enter・決定・返り点で閉じたら真、ほかの所をクリックして離れたら偽
        readonly Action<string, string, bool> give;
        readonly Field yomi, okuri;
        KanaPart kana;                   // 今の仮名（欄を出さないときは null）
        string note = "";                // 欄の下に出す文。空なら使い方
        bool bad;                        // note が、入れられない理由か
        bool editing, still;             // 欄に打っている間／絵にするだけのとき

        /// <summary>give を渡すと、仮名の欄も出す。</summary>
        public Box(Action<string> choose, Action<string, string, bool> give)
        {
            this.choose = choose; this.give = give;
            yomi = new Field(this, false); okuri = new Field(this, true);
            Controls.Add(yomi); Controls.Add(okuri);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; TopMost = false; KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Color.White; Opacity = 0.86;
            timer.Tick += (s, e) =>
            {
                try { if (!keys && !editing && !Bounds.Contains(Cursor.Position) && ++idle > 24) Dismiss("時間"); }
                catch (System.ComponentModel.Win32Exception) { }      // 画面のロック中など
            };
        }

        protected override bool ShowWithoutActivation { get { return !keys; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; if (!keys) p.ExStyle |= 0x08000000; p.ClassStyle |= 0x20000; p.Parent = owner; return p; }  // 道具窓・前に出ない・影
        }

        public bool KeyMode { get { return Visible && keys && !editing; } }
        public bool Editing { get { return editing; } }
        int Cell { get { return (int)(32 * scale); } }
        int Margin4 { get { return (int)(5 * scale); } }
        int Foot { get { return (int)(18 * scale); } }
        int Rows { get { return wide || keys ? 4 : 2; } }
        int Px(double v) { return (int)Math.Round(v * scale); }
        int KanaTop { get { return Margin4 + Rows * Cell + Foot; } }
        Rectangle FieldAt(int i) { return new Rectangle(Margin4 + Px(52), KanaTop + Px(3) + i * Px(27), Width - 2 * Margin4 - Px(52 + 42), Px(24)); }
        Rectangle OkAt { get { return new Rectangle(Width - Margin4 - Px(38), KanaTop + Px(3), Px(37), Px(51)); } }
        bool CanType { get { return kana != null && kana.Problem == ""; } }
        string Note { get { return note != "" ? note : editing ? "Enter 決定　Esc やめる" : "空にすると消えます"; } }
        int NoteHeight
        {
            get { using (var f = NoteFont()) return Math.Max(Px(17), TextRenderer.MeasureText(Note, f, new Size(Width - 2 * Margin4, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + Px(3)); }
        }
        Font NoteFont() { return new Font("Yu Gothic UI", 11 * scale, FontStyle.Regular, GraphicsUnit.Pixel); }

        public void Popup(IntPtr owner, Point at, Rectangle parent, string expected, bool keyMode, KanaPart kana = null)
        {
            Dismiss();
            this.kana = give == null ? null : kana; note = kana == null || kana.Problem == "" ? "" : kana.Problem + "。欄では直せません。文字で直してください。"; bad = note != "";
            this.expected = expected; this.owner = owner; keys = keyMode; wide = false; hover = -1; idle = 0;
            if (IsHandleCreated) RecreateHandle();
            using (var g = Graphics.FromHwnd(owner)) scale = Math.Max(1, g.DpiX / 96);
            Place(at, parent);
            ActiveControl = null;
            yomi.Set(this.kana == null ? "" : this.kana.Yomi, this.kana != null, CanType); okuri.Set(this.kana == null ? "" : this.kana.Okuri, this.kana != null, CanType);
            Show();
            timer.Start();
            if (keys) { Native.ImmAssociateContext(Handle, IntPtr.Zero); Activate(); }
            Fade(keys);
        }

        /// <summary>半透明の濃さ。選ぼうとしている間は少し濃くする。画面が使えないときの失敗は、箱の動きに関係しないので無視する。</summary>
        void Fade(bool strong)
        {
            try { Opacity = strong ? 0.96 : 0.86; } catch (System.ComponentModel.Win32Exception) { }
        }

        /// <summary>返り点の付く所（親字の左下）の左に、親字を隠さないように置く。</summary>
        void Place(Point at, Rectangle parent)
        {
            Fit(false);
            int right = parent.IsEmpty ? at.X - (int)(14 * scale) : parent.Left - (int)(4 * scale);
            int top = parent.IsEmpty ? at.Y - Cell / 2 : parent.Top + parent.Height / 2;
            var area = Screen.FromPoint(at).WorkingArea;
            int left = right - Width;
            if (left < area.Left) left = (parent.IsEmpty ? at.X : parent.Right) + (int)(14 * scale);
            Location = new Point(Math.Max(area.Left, Math.Min(left, area.Right - Width)), Math.Max(area.Top, Math.Min(top, area.Bottom - Height)));
        }

        /// <summary>中身に合わせて大きさを決め、欄を並べる。keep なら、画面の下へはみ出さないように位置も直す。</summary>
        void Fit(bool keep)
        {
            Width = Choice.Columns * Cell + 2 * Margin4;
            int h = Rows * Cell + Foot + 2 * Margin4 + (kana == null ? 0 : Px(3 + 2 * 27) + NoteHeight);
            if (kana != null) { yomi.Place(FieldAt(0), scale); okuri.Place(FieldAt(1), scale); }
            if (h == Height) return;
            Height = h;
            if (keep) Top = Math.Max(Screen.FromControl(this).WorkingArea.Top, Math.Min(Top, Screen.FromControl(this).WorkingArea.Bottom - h));
        }

        void Say(string m) { if (note == m) return; note = m; bad = m != ""; Fit(true); Invalidate(); }

        // ---- 仮名の欄 ----

        /// <summary>欄に打ち始める。Wordの窓が前でなくなるので、その知らせで箱を閉じないよう、先に印を付ける。</summary>
        internal void Begin(Field f, bool all)
        {
            if (editing || !CanType) return;
            editing = true;
            Native.SetWindowLong(Handle, -20, Native.GetWindowLong(Handle, -20) & ~0x08000000);      // 前に出られるようにする
            Fade(true); Invalidate();
            BeginInvoke((Action)(() =>
            {
                if (!editing) return;
                Activate(); f.Focus();
                if (all) f.SelectAll();
                Pump();
            }));
        }

        /// <summary>
        /// 欄に打っている間だけ、Wordの代わりにメッセージを配る。Wordの受け付けのままでは、
        /// Backspaceや矢印、Ctrl＋Zなどのキーが、欄ではなく文書への操作として使われることがあるため。
        /// </summary>
        void Pump()
        {
            Native.Message m;
            while (editing && IsHandleCreated)
            {
                int got = Native.GetMessageW(out m, IntPtr.Zero, 0, 0);
                if (got == 0) { Native.PostQuitMessage((int)m.W); break; }
                if (got < 0) break;
                Native.TranslateMessage(ref m); Native.DispatchMessageW(ref m);
            }
            editing = false;
        }

        /// <summary>欄の字を確かめる。入れられなければ理由を出して偽。</summary>
        bool Check(out string y, out string o)
        {
            y = yomi.Text; o = okuri.Text;
            string m = Rules.CleanKana(ref y, ref o);
            Say(m);
            return m == "";
        }

        /// <summary>打った仮名で決める。入れられない字があれば、閉じずに理由を出す。</summary>
        bool Decide()
        {
            string y, o;
            if (!Check(out y, out o)) { System.Media.SystemSounds.Beep.Play(); return false; }
            End("仮名を決めた");
            Give(y, o, true);
            return true;
        }
        void Give(string y, string o, bool decided) { if (y != kana.Yomi || o != kana.Okuri) give(y, o, decided); }
        void End(string why) { editing = false; Dismiss(why); }

        /// <summary>打っている途中でほかの所をクリックした。打った仮名は捨てずに渡す。</summary>
        public void Release()
        {
            if (!editing) return;
            string y = yomi.Text, o = okuri.Text;
            End("欄を離れた");
            Give(y, o, false);
        }

        internal void Typed() { if (!editing) return; string y, o; Check(out y, out o); }
        internal void Down(Field f, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) Decide();
            else if (e.KeyCode == Keys.Escape) End("やめた");
            else if (e.KeyCode == Keys.A && e.Control) f.SelectAll();
            else if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { var to = f == yomi ? okuri : yomi; to.Focus(); to.SelectAll(); }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        /// <summary>仮名を打つ欄。読みはひらがな、送りはカタカナで見せる。</summary>
        internal sealed class Field : TextBox
        {
            readonly Box box; readonly bool kata;
            bool busy, fresh;
            public Field(Box box, bool kata)
            {
                this.box = box; this.kata = kata;
                AutoSize = false; TabStop = false; BorderStyle = BorderStyle.FixedSingle; Visible = false; ImeMode = ImeMode.Hiragana; MaxLength = 40; ShortcutsEnabled = true;
            }
            public void Place(Rectangle r, float scale)
            {
                if (Font.Unit != GraphicsUnit.Pixel || Math.Abs(Font.Size - 15 * scale) > .1) Font = new Font("Yu Gothic UI", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
                Bounds = r;
            }
            public void Set(string text, bool show, bool enabled) { busy = true; Text = text; busy = false; fresh = true; Visible = show; Enabled = enabled; ClearUndo(); }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SendMessageW(Handle, 0xD8, (IntPtr)1, (IntPtr)4); }     // 変換の途中で離れたら、その字を確定する
            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                if (busy) return;
                string t = kata ? Rules.ToKata(Text) : Rules.ToHira(Text);
                if (t != Text) { int at = SelectionStart; busy = true; Text = t; SelectionStart = at; busy = false; }
                box.Typed();
            }
            protected override void OnKeyDown(KeyEventArgs e) { box.Down(this, e); base.OnKeyDown(e); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x21 || m.Msg == 0x201) box.Begin(this, false);
                base.WndProc(ref m);
                if (m.Msg == 0x202 && fresh) { fresh = false; if (SelectionLength == 0) SelectAll(); }       // 初めのクリックでは全部を選び、そのまま打ち替えられるようにする
            }
        }

        public string Trace = "";         // 最後に閉じた理由（動きを調べるため）

        public void Dismiss(string why = "")
        {
            timer.Stop(); editing = false;
            if (Visible && why != "") Trace = why;
            if (!Visible) return;
            if (Native.GetActiveWindow() == Handle) { Native.SetForegroundWindow(owner); Native.SetActiveWindow(owner); }      // 閉じた後、続けて打てるようにWordへ戻す
            Hide();
        }

        const int Ok = 100;              // 「決定」のボタン
        int At(Point p)
        {
            int c = (p.X - Margin4) / Cell, r = (p.Y - Margin4) / Cell;
            int i = r * Choice.Columns + c;
            if (kana != null && CanType && OkAt.Contains(p)) return Ok;
            return p.X < Margin4 || p.Y < Margin4 || c >= Choice.Columns || r >= Rows || Choice.All[i] == null ? -1 : i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            idle = 0; Fade(true);
            int i = At(e.Location);
            if (i != hover) { hover = i; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Fade(keys || editing); Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = At(e.Location);
            if (i == Ok) { if (editing) Decide(); else Dismiss("決定"); return; }
            if (i >= 0) { Pick(Choice.All[i]); return; }
            if (e.Y > KanaTop - Foot && e.Y < KanaTop && Rows == 2) { wide = true; Fit(true); Invalidate(); }
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (editing) BeginInvoke((Action)Release);         // 変換中の字が欄に確定してから受け取る
            else if (keys) Dismiss("前面でなくなった");
        }

        /// <summary>Alt＋F4 では、箱を捨てずに隠す（次のクリックでも使うため）。</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss("閉じるキー"); }
            base.OnFormClosing(e);
        }

        /// <summary>「文字で打つ」の画面から出したときのキー。Wordの文書から出したときは、フックが先に受けるのでここへは来ない。</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (keys && !editing) { Press(e.KeyCode); e.Handled = e.SuppressKeyPress = true; }
            base.OnKeyDown(e);
        }

        /// <summary>キーで選ぶ。使ったキーなら真。</summary>
        public bool Press(Keys k)
        {
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) k = Keys.D0 + (k - Keys.NumPad0);
            if (k == Keys.Back || k == Keys.Delete) k = Keys.D0;
            if (k == Keys.Escape || k == Keys.F2) { Dismiss(); return true; }
            if (k == Keys.Tab && CanType) { Begin(yomi, true); return true; }
            foreach (var c in Choice.All) if (c != null && c.Key == k) { Pick(c); return true; }
            return k != Keys.ShiftKey && k != Keys.ControlKey && k != Keys.Menu;
        }

        void Pick(Choice c) { if (editing && !Decide()) return; Dismiss(); choose(c.Mark); }      // 打ちかけの仮名も入れる

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 && !keys && !editing) { m.Result = (IntPtr)3; return; }   // 押されても前に出ない（MA_NOACTIVATE）
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }

        void Draw(Graphics g)
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var big = new Font("Yu Gothic UI", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var two = new Font("Yu Gothic UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var small = new Font("Yu Gothic UI", 9 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var foot = new Font("Yu Gothic UI", 11 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                for (int i = 0; i < Rows * Choice.Columns; i++)
                {
                    var c = Choice.All[i];
                    if (c == null) continue;
                    var r = new Rectangle(Margin4 + i % Choice.Columns * Cell, Margin4 + i / Choice.Columns * Cell, Cell, Cell);
                    r.Inflate(-1, -1);
                    bool next = c.Mark.Length == 1 && expected.IndexOf(c.Mark[0]) >= 0;
                    using (var b = new SolidBrush(i == hover ? Color.FromArgb(204, 226, 255) : next ? Color.FromArgb(255, 236, 179) : Color.FromArgb(243, 245, 248))) g.FillRectangle(b, r);
                    if (next) using (var p = new Pen(Color.FromArgb(230, 160, 0), Math.Max(1, scale))) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
                    var body = keys ? new Rectangle(r.X, r.Y - (int)(3 * scale), r.Width, r.Height) : r;
                    g.DrawString(c.Face, c.Face.Length > 1 ? two : big, c.Mark == "" ? Brushes.Firebrick : Brushes.Black, body, mid);
                    if (keys) TextRenderer.DrawText(g, c.KeyName, small, new Rectangle(r.X, r.Bottom - (int)(12 * scale), r.Width - 1, (int)(12 * scale)), Color.RoyalBlue, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                string more = keys ? CanType ? "青いキーで選ぶ　Tab 仮名　Esc 閉じる" : "青い文字のキーで選ぶ　Esc 閉じる" : Rows == 2 ? "甲乙・天地を出す ▼" : "";
                TextRenderer.DrawText(g, more, foot, new Rectangle(0, KanaTop - Foot + 1, Width, Foot), Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (kana != null) DrawKana(g, foot, mid);
            }
            using (var p = new Pen(Color.FromArgb(120, 130, 145))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        void DrawKana(Graphics g, Font f, StringFormat mid)
        {
            using (var p = new Pen(Color.FromArgb(205, 211, 220))) g.DrawLine(p, Margin4, KanaTop - 1, Width - Margin4, KanaTop - 1);
            for (int i = 0; i < 2; i++)
            {
                var r = FieldAt(i);
                TextRenderer.DrawText(g, i == 0 ? "読み仮名" : "送り仮名", f, new Rectangle(Margin4, r.Top, r.Left - Margin4, r.Height), CanType ? Color.Black : Color.Gray, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (!still) continue;                        // 絵にするときは、欄も描く
                g.FillRectangle(Brushes.White, r); g.DrawRectangle(Pens.Gray, r.X, r.Y, r.Width - 1, r.Height - 1);
                using (var b = new Font("Yu Gothic UI", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel)) TextRenderer.DrawText(g, i == 0 ? kana.Yomi : kana.Okuri, b, r, Color.Black, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
            using (var b = new SolidBrush(hover == Ok ? Color.FromArgb(204, 226, 255) : Color.FromArgb(228, 234, 243))) g.FillRectangle(b, OkAt);
            using (var b = new Font("Yu Gothic UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("決定", b, CanType ? Brushes.Black : Brushes.Gray, OkAt, mid);
            using (var n = NoteFont()) TextRenderer.DrawText(g, Note, n, new Rectangle(Margin4, KanaTop + Px(3 + 2 * 27), Width - 2 * Margin4, NoteHeight), bad ? Color.Firebrick : Color.DimGray, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }

        /// <summary>取説と確認のための絵。</summary>
        public Bitmap Picture(string expected, bool keyMode, bool wide, float scale, KanaPart kana)
        {
            this.expected = expected; keys = keyMode; this.wide = wide; this.scale = scale; this.kana = kana; still = true;
            note = kana == null || kana.Problem == "" ? "" : kana.Problem + "。欄では直せません。文字で直してください。"; bad = note != "";
            Place(Point.Empty, Rectangle.Empty);
            var b = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(b)) Draw(g);
            return b;
        }
    }

    /// <summary>リボンの絵。親字の升と、返り点の付く位置を描く。</summary>
    public static class Icons
    {
        public static Bitmap Draw(string id, string face)
        {
            var b = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(b))
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var gray = new Pen(Color.FromArgb(170, 178, 190), 2))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.White);
                if (id == "kaeri")
                {
                    g.DrawRectangle(gray, 26, 3, 34, 30);                          // 親字
                    int n = face.Length;
                    using (var f = new Font("Yu Gothic UI", n > 1 ? 24 : 38, FontStyle.Bold, GraphicsUnit.Pixel))
                        if (n > 1) { g.DrawString(face.Substring(0, 1), f, Brushes.Black, new RectangleF(2, 12, 34, 28), mid); g.DrawString(face.Substring(1), f, Brushes.Black, new RectangleF(2, 36, 34, 28), mid); }
                        else g.DrawString(face, f, Brushes.Black, new RectangleF(-2, 18, 46, 48), mid);
                }
                else if (id == "frame")
                {
                    using (var p = new Pen(Color.FromArgb(40, 90, 170), 3)) g.DrawRectangle(p, 5, 5, 53, 53);
                    using (var f = new SolidBrush(Color.FromArgb(120, 130, 145)))
                        for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) if (face == "in" || c < 2 || r < 2) g.FillRectangle(f, 44 - c * 16, 12 + r * 15, 9, 9);
                    if (face == "fit") using (var p = new Pen(Color.OrangeRed, 4) { StartCap = LineCap.ArrowAnchor, EndCap = LineCap.ArrowAnchor }) g.DrawLine(p, 14, 56, 14, 28);
                }
                else
                {
                    using (var f = new Font("Yu Gothic UI", face.Length > 1 ? 27 : 40, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var c = new SolidBrush(id == "kana" ? Color.FromArgb(40, 90, 170) : Color.FromArgb(50, 55, 65)))
                        g.DrawString(face, f, c, new RectangleF(-6, 0, 76, 64), mid);
                }
                g.DrawRectangle(new Pen(Color.FromArgb(215, 220, 228)), 0, 0, 63, 63);
            }
            return b;
        }
    }
}
