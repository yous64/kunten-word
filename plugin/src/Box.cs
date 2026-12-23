// 返り点の候補を出す半透明のボックス。文書には何も足さない別の窓なので、保存や印刷には出ない。
// 訓点の文字をクリックしたときと、F2を押したときだけ出す。クリックで出したときは入力の邪魔にならないよう、ボックスにカーソルを移さない。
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

        public Box(Action<string> choose)
        {
            this.choose = choose;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; TopMost = false; KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Color.White; Opacity = 0.86;
            timer.Tick += (s, e) =>
            {
                try { if (!keys && !Bounds.Contains(Cursor.Position) && ++idle > 24) Dismiss("時間"); }
                catch (System.ComponentModel.Win32Exception) { }      // 画面のロック中など
            };
        }

        protected override bool ShowWithoutActivation { get { return !keys; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; if (!keys) p.ExStyle |= 0x08000000; p.ClassStyle |= 0x20000; p.Parent = owner; return p; }  // 道具窓・前に出ない・影
        }

        public bool KeyMode { get { return Visible && keys; } }
        int Cell { get { return (int)(32 * scale); } }
        int Margin4 { get { return (int)(5 * scale); } }
        int Foot { get { return (int)(18 * scale); } }
        int Rows { get { return wide || keys ? 4 : 2; } }

        public void Popup(IntPtr owner, Point at, Rectangle parent, string expected, bool keyMode)
        {
            Dismiss();
            this.expected = expected; this.owner = owner; keys = keyMode; wide = false; hover = -1; idle = 0;
            if (IsHandleCreated) RecreateHandle();
            using (var g = Graphics.FromHwnd(owner)) scale = Math.Max(1, g.DpiX / 96);
            Place(at, parent);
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
            Size = new Size(Choice.Columns * Cell + 2 * Margin4, Rows * Cell + Foot + 2 * Margin4);
            int right = parent.IsEmpty ? at.X - (int)(14 * scale) : parent.Left - (int)(4 * scale);
            int top = parent.IsEmpty ? at.Y - Cell / 2 : parent.Top + parent.Height / 2;
            var area = Screen.FromPoint(at).WorkingArea;
            int left = right - Width;
            if (left < area.Left) left = (parent.IsEmpty ? at.X : parent.Right) + (int)(14 * scale);
            Location = new Point(Math.Max(area.Left, Math.Min(left, area.Right - Width)), Math.Max(area.Top, Math.Min(top, area.Bottom - Height)));
        }

        public string Trace = "";         // 最後に閉じた理由（動きを調べるため）

        public void Dismiss(string why = "")
        {
            timer.Stop();
            if (Visible && why != "") Trace = why;
            if (Visible) Hide();
        }

        int At(Point p)
        {
            int c = (p.X - Margin4) / Cell, r = (p.Y - Margin4) / Cell;
            int i = r * Choice.Columns + c;
            return p.X < Margin4 || p.Y < Margin4 || c >= Choice.Columns || r >= Rows || Choice.All[i] == null ? -1 : i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            idle = 0; Fade(true);
            int i = At(e.Location);
            if (i != hover) { hover = i; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Fade(keys); Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = At(e.Location);
            if (i >= 0) { Pick(Choice.All[i]); return; }
            if (e.Y > Height - Foot - Margin4 && Rows == 2) { wide = true; Height += 2 * Cell; Invalidate(); }
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (keys) Dismiss("前面でなくなった"); }

        /// <summary>キーで選ぶ。使ったキーなら真。</summary>
        public bool Press(Keys k)
        {
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) k = Keys.D0 + (k - Keys.NumPad0);
            if (k == Keys.Back || k == Keys.Delete) k = Keys.D0;
            if (k == Keys.Escape || k == Keys.F2) { Dismiss(); return true; }
            foreach (var c in Choice.All) if (c != null && c.Key == k) { Pick(c); return true; }
            return k != Keys.ShiftKey && k != Keys.ControlKey && k != Keys.Menu;
        }

        void Pick(Choice c) { Dismiss(); choose(c.Mark); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 && !keys) { m.Result = (IntPtr)3; return; }   // 押されても前に出ない（MA_NOACTIVATE）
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
                string note = keys ? "青い文字のキーで選ぶ　Esc 閉じる" : Rows == 2 ? "甲乙・天地を出す ▼" : "";
                TextRenderer.DrawText(g, note, foot, new Rectangle(0, Height - Foot - Margin4 + 2, Width, Foot), Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            using (var p = new Pen(Color.FromArgb(120, 130, 145))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        /// <summary>取説と確認のための絵。</summary>
        public Bitmap Picture(string expected, bool keyMode, bool wide, float scale)
        {
            this.expected = expected; keys = keyMode; this.wide = wide; this.scale = scale;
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
