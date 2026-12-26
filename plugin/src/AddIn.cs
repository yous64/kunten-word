// Wordアドインの本体。リボン、キー、クリックの受け口をまとめる。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;

namespace Kunten
{
    [ComVisible(true), Guid("7E3B0C52-6D0A-4C35-9E1B-2F5A8D41C7A6"), ProgId("KuntenWord.AddIn"), ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed partial class AddIn : IDTExtensibility2, IRibbonExtensibility
    {
        WordOps ops;
        dynamic app, ribbon;
        WordEvents events;
        IConnectionPoint point;
        int cookie;
        IntPtr keyHook, mouseHook;
        Native.HookProc keyProc, mouseProc;      // 回収されないように持っておく
        Box box;
        Control poster;                          // Wordの処理が一段落してから動かすための受け皿
        bool inKunten, boxOn = true, modal;
        System.Threading.Timer settle;                           // 少し待ってからカーソルの場所を調べる。画面用のタイマーは、Wordが何もしていない間は届かないことがあるので使わない
        const int Quick = 60, AfterClick = 200;                  // クリックの後は、ダブルクリックの2回目が来ないかを少し待つ
        bool pressed, clicked;                                   // 文章の上で左ボタンを押した／押した所でそのまま離した
        Point pressedAt;
        int target = -1;                                         // 候補を選んだとき、返り点を付ける字（−1なら今のカーソルの字）
        Spot spot;                                               // 仮名の欄が指している字
        Action pending;                                          // 欄を離れたときに、まだ文書へ入れていない仮名
        int keyCount;

        // ---- 接続 ----
        public void OnConnection(object application, int mode, object addIn, ref Array custom)
        {
            app = application; ops = new WordOps(application);
            try { addIn.GetType().InvokeMember("Object", System.Reflection.BindingFlags.SetProperty, null, addIn, new object[] { this }); } catch { }
            poster = new Control(); poster.CreateControl(); var force = poster.Handle;
            box = new Box(Choose, Give);
            settle = new System.Threading.Timer(x => { try { poster.BeginInvoke((Action)Settled); } catch (InvalidOperationException) { } }, null, -1, -1);
            events = new WordEvents { SelectionChanged = Moved, Deactivated = () => { if (!box.KeyMode && !box.Editing) box.Dismiss("Wordの窓が変わった"); } };
            var id = typeof(IWordEvents).GUID;
            ((IConnectionPointContainer)application).FindConnectionPoint(ref id, out point);
            point.Advise(events, out cookie);
            keyProc = OnKey; mouseProc = OnMouse;
            int thread = Native.GetCurrentThreadId();
            keyHook = Native.SetWindowsHookEx(2, keyProc, IntPtr.Zero, thread);
            mouseHook = Native.SetWindowsHookEx(7, mouseProc, IntPtr.Zero, thread);
        }
        public void OnDisconnection(int mode, ref Array custom)
        {
            Native.UnhookWindowsHookEx(keyHook); Native.UnhookWindowsHookEx(mouseHook);
            try { point.Unadvise(cookie); } catch { }
            settle.Dispose(); box.Dispose(); poster.Dispose();
            ribbon = null; app = null; ops = null; point = null;
            GC.Collect(); GC.WaitForPendingFinalizers();
        }
        public void OnAddInsUpdate(ref Array custom) { }
        public void OnStartupComplete(ref Array custom) { }
        public void OnBeginShutdown(ref Array custom) { box.Dismiss(); }

        // ---- 外から（リボン・キー・マクロ）呼ぶ命令 ----

        /// <summary>
        /// 命令を1つ実行し、知らせることがあれば文で返す。マクロからは
        /// Application.COMAddIns("KuntenWord.AddIn").Object.Run "返り点", "㆑" のように呼べる。
        /// </summary>
        public string Run(string command, string argument)
        {
            try
            {
                switch (command)
                {
                    case "返り点": return argument == "㆐" ? ops.Goufu() : ops.Kaeri(argument ?? "");
                    case "送り仮名": return ops.Kana(true);
                    case "読み仮名": return ops.Kana(false);
                    case "仮名": { var v = (argument + "|").Split('|'); return ops.SetKana(null, v[0], v[1], true); }       // 「読み|送り」。空なら消す
                    case "仮名を見る": { string x; Rectangle r; int c; Spot s; return !ops.CaretInfo(null, out x, out r, out c, out s) ? "なし" : s.Kana.Problem != "" ? "直せない： " + s.Kana.Problem : s.Kana.Yomi + "|" + s.Kana.Okuri; }
                    case "記号": return ops.Symbol(argument);
                    case "傍線": return ops.Line();
                    case "書式": return ops.FormatSelection(argument);
                    case "書体": return ops.Face(argument);
                    case "大きさ": return ops.Look(Number(argument), 0);
                    case "大きく": return ops.Look(NextSize(1), 0);
                    case "小さく": return ops.Look(NextSize(-1), 0);
                    case "行の間隔": return ops.Look(0, ParsePitch(argument));
                    case "列を切る": return ops.BreakColumn();
                    case "空白": return ops.Space(string.IsNullOrEmpty(argument) ? 1 : int.Parse(argument));
                    case "列の頭": return ops.HeadSpace();
                    case "字下げ": return ops.Shift(int.Parse(argument));
                    case "改行と空白を消す": return ops.Clear();
                    case "枠を広げる": return ops.Widen();
                    case "元に戻す": return (bool)app.ActiveDocument.Undo(1) ? "" : "元に戻す操作がありません。";
                    case "取り込み": return Import(argument);
                    case "枠": return ops.Frame(ParseFrame(argument));
                    case "点検": return string.Join("\n", ops.Inspect(false).ToArray());
                    case "点検と直し": return ops.Undoable("訓点の点検", () => string.Join("\n", ops.Inspect(true).ToArray()));
                    case "キー": return Pressed(0, Convert.ToInt32(argument, 16), 1) ? "使った" : "Wordに渡した";      // 確認用。キーを押したのと同じ処理をする
                    case "クリック": return Click(argument);                                                          // 確認用。マウスで押して離したのと同じ処理をする
                    case "箱で選ぶ": if (!box.Visible) return "箱が出ていない"; box.Dismiss(); Choose(argument); return "";
                    case "字の位置": { string x; Rectangle r; int c; Spot s; return ops.CaretInfo(null, out x, out r, out c, out s) ? r.Left + "," + r.Top + "," + r.Width + "," + r.Height : "なし"; }
                    case "状態": return "リボン=" + (ribbon != null) + " 訓点の中=" + inKunten + " 候補=" + (box.Visible ? box.Editing ? "仮名" : box.KeyMode ? "キー" : "クリック" : "なし") + " 置き場所=" + box.Bounds + " 表示=" + face + "/" + sizeText + "/" + pitchText + " フック=" + (keyHook != IntPtr.Zero && mouseHook != IntPtr.Zero) + " キー=" + keyCount + " 位置不明=" + WordOps.Unknown + " 閉じた理由=" + box.Trace;
                    default: return "知らない命令です： " + command;
                }
            }
            catch (KuntenException e) { return "できません： " + e.Message; }
        }

        /// <summary>「場所=箱;文字=14;字数=22｜｜白文｜｜書き下し文」の形で渡すと、変換して入れる。画面からは OnImport が使う。</summary>
        string Import(string argument)
        {
            var v = argument.Split(new[] { "｜｜" }, StringSplitOptions.None);
            var made = Importer.Convert(v[1], v[2]);
            if (made.Kaeri + made.Okuri + made.Yomi == 0) return "できません： " + string.Join(" ", made.Notes.ToArray());
            string m = ops.Paste(made.Text, ParseFrame(v[0]));
            return string.Join(" ", made.Notes.ToArray()) + m;
        }

        static double Number(string s)
        {
            double v;
            s = (s ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace("pt", "").Trim();
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) throw new KuntenException("数字で入れてください。");
            return Math.Round(v * 2) / 2;
        }

        static readonly double[] Sizes = { 8, 9, 10, 10.5, 11, 12, 13, 14, 16, 18, 20, 22, 24, 28, 32, 36, 48, 72 };
        double NextSize(int way)
        {
            string f; double size, p;
            if ((int)app.Documents.Count == 0 || !ops.Look(out f, out size, out p)) throw new KuntenException("訓点の文章の中にカーソルを置いてから使ってください。");
            if (way > 0) { foreach (double s in Sizes) if (s > size + .1) return s; return size; }
            for (int i = Sizes.Length - 1; i >= 0; i--) if (Sizes[i] < size - .1) return Sizes[i];
            return size;
        }

        static readonly string[] PitchNames = { "せまい", "標準", "ひろい", "もっとひろい" };
        /// <summary>行の間隔。名前か、ptの数字（今の文字の大きさでの、列の中心から中心まで）。返すのは14ptのときの値。</summary>
        double ParsePitch(string s)
        {
            int k = Array.IndexOf(PitchNames, (s ?? "").Trim());
            if (k >= 0) return Geometry.Pitches[k];
            string f; double size, p, v = Number(s);
            if ((int)app.Documents.Count == 0 || !ops.Look(out f, out size, out p)) throw new KuntenException("訓点の文章の中にカーソルを置いてから使ってください。");
            return v * 14 / size;
        }

        /// <summary>「場所=箱;文字=12;字数=10;列数=2」の形の指定を読む。</summary>
        static FrameSpec ParseFrame(string s)
        {
            var f = new FrameSpec();
            foreach (var part in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                string v = kv[1];
                switch (kv[0])
                {
                    case "場所": f.Place = v; break;
                    case "書体": f.Font = v; break;
                    case "文字": f.Size = double.Parse(v); break;
                    case "字数": f.Chars = int.Parse(v); break;
                    case "列数": f.Cols = int.Parse(v); break;
                    case "列の間": f.Pitch = double.Parse(v); break;
                    case "たて": f.H = double.Parse(v) * Geometry.Mm; f.BySize = true; break;
                    case "よこ": f.W = double.Parse(v) * Geometry.Mm; f.BySize = true; break;
                    case "全部入れる": f.FitText = v == "1"; break;
                    case "改行": f.Break = v == "1"; break;
                    case "枠線": f.Border = v == "1"; break;
                    case "選択を移す": f.TakeSelection = v == "1"; break;
                    case "避け方": f.Wrap = int.Parse(v); break;
                    default: throw new KuntenException("枠の指定が違います： " + part);
                }
            }
            return f;
        }

        /// <summary>画面から実行するとき。知らせは状態バー、失敗は画面に出す。</summary>
        void Do(string command, string argument = null)
        {
            Safely(() =>
            {
                string m = Run(command, argument);
                if (m.StartsWith("できません： ")) Show(m.Substring(7), MessageBoxIcon.Warning);
                else if (m != "") app.StatusBar = m;
            });
            Refresh();
        }

        /// <summary>文章の長さが変わる命令。枠に入りきらなくなったら、広げるかを聞く。</summary>
        void DoAndFit(string command, string argument)
        {
            Do(command, argument);
            Safely(OfferWiden);
        }
        void OfferWiden()
        {
            if ((int)app.Documents.Count == 0 || !ops.Overflows()) return;
            if (MessageBox.Show(Owner, "文章が枠に入りきらなくなりました。枠を横に広げますか。\n（文字を小さくしても入ります。Ctrl+Z で元に戻せます）", "訓読文", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string m = ops.Widen();
            if (m.StartsWith("用紙")) Show(m, MessageBoxIcon.Information); else app.StatusBar = m;
        }

        // ---- リボンの書体・大きさ・間隔の表示 ----

        string face = "", sizeText = "", pitchText = "";

        /// <summary>カーソルの所の書体・大きさ・間隔が変わっていたら、リボンの表示を直す。force なら変わっていなくても直す（ボタンの見た目が先に変わるため）。</summary>
        void Refresh(bool force = false)
        {
            string f = "", s = "", p = "";
            try
            {
                string font; double size, pitch;
                if ((int)app.Documents.Count > 0 && ops.Look(out font, out size, out pitch))
                {
                    f = font; s = size.ToString("0.#");
                    if (pitch > 0)
                    {
                        p = Math.Round(pitch * size / 14, 1).ToString("0.#") + "pt";
                        for (int i = 0; i < PitchNames.Length; i++) if (Math.Abs(pitch - Geometry.Pitches[i]) < .25) p = PitchNames[i];
                    }
                }
            }
            catch (COMException) { }
            if (!force && f == face && s == sizeText && p == pitchText) return;
            face = f; sizeText = s; pitchText = p;
            if (ribbon == null) return;
            foreach (string id in new[] { "lMin", "lGot", "lSize", "lPitch" }) ribbon.InvalidateControl(id);
        }
        public bool GetFace(object control) { return face == Tag(control); }
        public void OnFace(object control, bool pressed) { Do("書体", Tag(control)); Refresh(true); }
        public string GetSize(object control) { return sizeText; }
        public string GetPitch(object control) { return pitchText; }
        public void OnSize(object control, string text) { DoAndFit("大きさ", text); Refresh(true); }
        public void OnPitch(object control, string text) { DoAndFit("行の間隔", text); Refresh(true); }
        /// <summary>改行・空白・大きさのボタン。</summary>
        public void OnLayout(object control) { var p = Tag(control).Split('|'); DoAndFit(p[2], p.Length > 3 ? p[3] : null); }

        void Safely(Action work)
        {
            if (!modal) Flush();
            bool outer = modal;
            modal = true;
            try { work(); }
            catch (KuntenException e) { Show(e.Message, MessageBoxIcon.Warning); }
            catch (Exception e)
            {
                var inner = e is System.Reflection.TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                Show("Wordがこの操作を受け付けませんでした。\n文書が編集できる状態か（保護・読み取り専用でないか）を確かめてください。\n\n" + inner.Message, MessageBoxIcon.Warning);
            }
            finally { modal = outer; }
        }

        IWin32Window Owner { get { try { return new WindowHandle((IntPtr)(int)app.ActiveWindow.Hwnd); } catch { return null; } } }
        void Show(string m, MessageBoxIcon icon) { MessageBox.Show(Owner, m, "訓読文", MessageBoxButtons.OK, icon); }

        // ---- 候補ボックス ----

        void Moved()
        {
            if (modal) return;
            Wait(clicked);
        }

        void Wait(bool afterClick) { settle.Change(afterClick ? AfterClick : Quick, -1); }

        void Settled()
        {
            if (Control.MouseButtons != MouseButtons.None) { Wait(false); return; }      // 押している間は待つ
            bool click = clicked;
            if (pending != null && modal) { clicked = click; Wait(false); return; }      // 別の画面が開いている間は待つ
            clicked = false;
            Settle();
            Follow(click);
        }

        /// <summary>カーソルが落ち着いた後の処理。訓点の文字を実際にクリックしたときだけ候補を出し、ほかの動き（キー、命令、余白のクリック）では消す。</summary>
        void Follow(bool click)
        {
            try
            {
                string expected; Rectangle place;
                dynamic sel = app.Selection;
                inKunten = WordOps.IsKunten((string)sel.Font.NameFarEast);
                Refresh();
                if (!click) { if (!box.KeyMode && !box.Editing) box.Dismiss("カーソルが動いた"); return; }
                if (!boxOn || !inKunten || Native.Composing() || !ops.CaretInfo(pressedAt, out expected, out place, out target, out spot)) { box.Dismiss("訓点の文字の上ではない"); return; }
                Open(expected, place, pressedAt, false);
            }
            catch (Exception e) { box.Trace = e.GetType().Name + " " + e.Message; }      // 候補が出ないだけにして、入力は止めない
        }

        void Open(string expected, Rectangle place, Point at, bool keys)
        {
            box.Popup((IntPtr)(int)app.ActiveWindow.Hwnd, place.IsEmpty ? at : new Point(place.Left, place.Top), place, expected, keys, spot.Kana);
        }

        void OpenByKey()
        {
            Safely(() =>
            {
                string expected; Rectangle place;
                if (!ops.CaretInfo(null, out expected, out place, out target, out spot)) { System.Media.SystemSounds.Beep.Play(); return; }
                var g = Native.ThreadInfo();
                var at = new Point(g.CaretRect.L, g.CaretRect.B);
                if (g.Caret == IntPtr.Zero || !Native.ClientToScreen(g.Caret, ref at)) at = Cursor.Position;
                Open(expected, place, at, true);
            });
        }

        void Choose(string mark)
        {
            // ボックスを閉じて、Wordにカーソルが戻ってから入れる
            int at = target;
            target = -1;
            poster.BeginInvoke((Action)(() => { if (at >= 0) Safely(() => app.Selection.SetRange(at, at)); Do("返り点", mark); inKunten = true; }));
        }

        /// <summary>箱の欄に打った仮名を文書に入れる。ほかの所をクリックして離れたときは、マウスのボタンが上がってから入れる。</summary>
        void Give(string yomi, string okuri, bool decided)
        {
            var at = spot;
            pending = () =>
            {
                Safely(() =>
                {
                    bool full = ops.Overflows();
                    string m = ops.SetKana(at, yomi, okuri, decided);
                    if (m != "") app.StatusBar = m;
                    if (!full) OfferWiden();
                });
                Refresh();
            };
            if (decided) poster.BeginInvoke((Action)Flush); else Wait(false);
        }
        void Flush()
        {
            box.Release();                                  // 欄に打っている途中でリボンのボタンなどを押したとき
            Settle();
        }
        void Settle()
        {
            var p = pending;
            pending = null;
            if (p != null) p();
        }

        // ---- キーとマウス ----

        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && Pressed(code, (int)w, l.ToInt64())) return (IntPtr)1;
            return Native.CallNextHookEx(keyHook, code, w, l);
        }

        /// <summary>F2とF3は、訓点の文字の中でだけ使う。それ以外の場所ではWordの元の働きのまま。</summary>
        bool Pressed(int code, int vk, long l)
        {
            bool down = (l & 0x80000000L) == 0;
            keyCount++;
            if (box.Editing) return false;                // 仮名の欄に打っている
            if (vk == 0xE5) vk = Native.MapVirtualKey((int)(l >> 16) & 0xFF, 1);      // 日本語入力が先に受けたキーを、元のキーに戻す
            if (box.KeyMode)
            {
                if (code == 0 && down) box.Press((Keys)vk);
                return true;
            }
            if (!down || code != 0) return false;
            if (box.Visible && vk != 0x10 && vk != 0x11 && vk != 0x12) box.Dismiss("キー");
            clicked = false;                              // クリックのすぐ後に打ち始めたら、候補は出さない
            bool plain = Native.GetKeyState(0x10) >= 0 && Native.GetKeyState(0x11) >= 0 && (l & 0x20000000L) == 0;
            if (modal || !inKunten || !plain || vk != 0x71 && vk != 0x72 || Native.Composing()) return false;
            poster.BeginInvoke(vk == 0x71 ? (Action)OpenByKey : () => Do("送り仮名"));
            return true;
        }

        IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            try
            {
                int m = (int)w;
                if (code >= 0 && (m == 0x20A || m == 0x20E) && box.Visible && !box.Editing) box.Dismiss();      // 画面を送ったら閉じる
                if (code == 0 && (m == 0x201 || m == 0x202 || m == 0x203))
                {
                    var i = (Native.MouseInfo)Marshal.PtrToStructure(l, typeof(Native.MouseInfo));
                    Button(m, i.At, Native.IsPage(i.Window));
                }
            }
            catch (Exception e) { box.Trace = e.GetType().Name + " " + e.Message; }
            return Native.CallNextHookEx(mouseHook, code, w, l);
        }

        /// <summary>左ボタン。文章の上で押し、動かさずに離したときだけクリックとみなす。範囲の選択とダブルクリックでは候補を出さない。</summary>
        void Button(int message, Point at, bool page)
        {
            if (message == 0x201) { pressed = page; pressedAt = at; clicked = false; return; }
            if (message == 0x203) { pressed = clicked = false; box.Dismiss("ダブルクリック"); return; }
            bool still = Math.Abs(at.X - pressedAt.X) <= 4 && Math.Abs(at.Y - pressedAt.Y) <= 4;
            clicked = pressed && still && !modal && Native.GetKeyState(0x10) >= 0 && Native.GetKeyState(0x11) >= 0;
            pressed = false;
            if (clicked) Wait(true);                      // カーソルが動かないクリック（同じ所をもう一度）でも出す
        }

        /// <summary>確認用。「x,y」で1回、「x,y,x2,y2」で押してから動かして離す、「x,y,2」で2回押す。</summary>
        string Click(string argument)
        {
            var v = Array.ConvertAll(argument.Split(','), int.Parse);
            var a = new Point(v[0], v[1]);
            Button(0x201, a, true); Button(0x202, v.Length == 4 ? new Point(v[2], v[3]) : a, true);
            if (v.Length == 3) { Button(0x203, a, true); Button(0x202, a, true); }
            return "";
        }

        // ---- リボン ----
        public string GetCustomUI(string id) { return Ribbon.Xml(); }
        public void OnRibbon(object ui) { ribbon = ui; }
        static string Id(object c) { return (string)((dynamic)c).Id; }
        static string Tag(object c) { return (string)((dynamic)c).Tag; }
        public object GetImage(object control)
        {
            var p = Tag(control).Split('|');
            return PictureConverter.Convert(Icons.Draw(p[0], p[1]));
        }
        public void OnKaeri(object control) { Do("返り点", Tag(control).Split('|')[2]); }
        public void OnCommand(object control) { var p = Tag(control).Split('|'); Do(p[2], p.Length > 3 ? p[3] : null); }
        public void OnSymbol(object control) { Do("記号", Tag(control).Split('|')[2]); }
        public bool GetBox(object control) { return boxOn; }
        public void OnBox(object control, bool pressed) { boxOn = pressed; if (!pressed) box.Dismiss(); }
        public void OnKeyBox(object control) { OpenByKey(); }

        public void OnImport(object control)
        {
            Safely(() =>
            {
                if ((int)app.Documents.Count == 0) throw new KuntenException("文書を開いてから使ってください。");
                dynamic sel = app.Selection, page = sel.Sections[1].PageSetup;
                string plain, read, font; double size, pitch;
                string picked = ops.SelectedText();
                bool ready = ops.Look(out font, out size, out pitch) && pitch > 0, vertical = (int)sel.Orientation == 1;
                Importer.Divide(ready ? "" : picked, out plain, out read);
                double height = (double)page.PageHeight - (double)page.TopMargin - (double)page.BottomMargin;
                using (var d = new ImportDialog(plain, read, vertical, ready, font, Geometry.Chars(height, 14)))
                {
                    if (d.ShowDialog(Owner) != DialogResult.OK) return;
                    // 選んであった文章は変換のもとなので、消さずに、その後ろへ枠を入れる
                    if (!ready && picked != "") sel.Collapse(0);
                    string m = ops.Paste(d.Result, d.Spec);
                    if (m != "") Show(m, MessageBoxIcon.Information);
                    if (d.Spec.Place == "今") OfferWiden();
                }
                inKunten = true;
            });
            Refresh();
        }

        public void OnFrame(object control)
        {
            bool here = Id(control) == "frameFit";
            Safely(() =>
            {
                if ((int)app.Documents.Count == 0) throw new KuntenException("文書を開いてから使ってください。");
                var holder = ops.Here();
                if (here && holder == null) throw new KuntenException("合わせたいテキストボックスか表のマスの中に、カーソルを置いてから押してください。");
                dynamic sel = app.Selection, page = sel.Sections[1].PageSetup;
                bool picked = holder == null && (int)sel.StoryType == 1 && (int)sel.End > (int)sel.Start;
                using (var d = new FrameDialog(holder, here, picked, (string)sel.Font.NameFarEast,
                    (double)page.PageWidth - (double)page.LeftMargin - (double)page.RightMargin, (double)page.PageHeight - (double)page.TopMargin - (double)page.BottomMargin))
                {
                    if (d.ShowDialog(Owner) != DialogResult.OK) return;
                    string m = ops.Frame(d.Spec);
                    if (m != "") Show(m, MessageBoxIcon.Information);
                }
                inKunten = true;
            });
        }

        public void OnText(object control)
        {
            Safely(() =>
            {
                if ((int)app.Documents.Count == 0) throw new KuntenException("文書を開いてから使ってください。");
                string before = ops.SelectedText();
                using (var d = new TextDialog(before))
                {
                    if (d.ShowDialog(Owner) != DialogResult.OK) return;
                    string after = d.Result;
                    if (before.IndexOf('\v') >= 0 && before.IndexOf('\r') < 0) after = after.Replace('\r', '\v');
                    string m = ops.Write(before, after);
                    if (m != "") Show(m, MessageBoxIcon.Information);
                }
            });
        }

        public void OnInspect(object control)
        {
            Safely(() =>
            {
                if ((int)app.Documents.Count == 0) throw new KuntenException("文書を開いてから使ってください。");
                var found = ops.Inspect(false);
                if (found.Count == 0) { Show("直す所はありませんでした。", MessageBoxIcon.Information); return; }
                var s = new StringBuilder(found.Count + " か所見つかりました。直しますか。\n（Ctrl+Z で元に戻せます）\n\n");
                for (int i = 0; i < Math.Min(12, found.Count); i++) s.Append("・" + found[i] + "\n");
                if (found.Count > 12) s.Append("ほか " + (found.Count - 12) + " か所");
                if (MessageBox.Show(Owner, s.ToString(), "訓点の点検", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Run("点検と直し", null);
                found = ops.Inspect(false);
                Show(found.Count == 0 ? "直しました。" : "自動では直せない所が残りました。\n\n・" + string.Join("\n・", found.GetRange(0, Math.Min(12, found.Count)).ToArray()), MessageBoxIcon.Information);
            });
        }

        public void OnHelp(object control)
        {
            Safely(() =>
            {
                string dir = Path.GetDirectoryName(new Uri(typeof(AddIn).Assembly.CodeBase).LocalPath), file = Path.Combine(dir, "取説.pdf");
                if (!File.Exists(file)) throw new KuntenException("取説が見つかりません。\n" + file);
                Process.Start(file);
            });
        }
    }

    static class Ribbon
    {
        static string Esc(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;"); }

        /// <summary>返り点のボタン。よく使う点は絵で大きく、ほかは字だけで小さく出す。</summary>
        static string Kaeri(string mark, string label, bool large)
        {
            var c = Array.Find(Choice.All, x => x != null && x.Mark == mark);
            return string.Format("<button id=\"k{0}\" label=\"{1}\" tag=\"{2}|{3}|{4}\" {5} onAction=\"OnKaeri\" screentip=\"{6}\" supertip=\"{7}\"/>",
                Array.IndexOf(Choice.All, c), Esc(label), mark == "" ? "text" : "kaeri", mark == "" ? "×" : mark == "㆐" ? "｜" : c.Face, mark, large ? "size=\"large\" getImage=\"GetImage\"" : "", c.Name,
                mark == "" ? "カーソルの字に付いた返り点を消します。" : "カーソルのそばの漢字に付けます。仮名の後・句読点の前の正しい位置に入ります。もう付いていれば取り替えます。");
        }

        static string Button(string id, string label, string tag, string action, bool large, string tip, string more)
        {
            return string.Format("<button id=\"{0}\" label=\"{1}\" tag=\"{2}\" {3} onAction=\"{4}\" screentip=\"{5}\" supertip=\"{6}\"/>", id, Esc(label), Esc(tag), large ? "size=\"large\" getImage=\"GetImage\"" : "", action, Esc(tip), Esc(more));
        }

        static string Toggle(string id, string label, string font)
        {
            return string.Format("<toggleButton id=\"{0}\" label=\"{1}\" tag=\"{2}\" getPressed=\"GetFace\" onAction=\"OnFace\" screentip=\"{2}\" supertip=\"選んだ文字を{1}にします。選んでいなければ、枠の全体が変わります。貼り付けた文章なら、左揃えと行の間隔も一緒に設定します。\"/>", id, label, font);
        }

        static string Combo(string id, string label, string width, string get, string set, string tip, string more, string[] items)
        {
            var s = new StringBuilder(string.Format("<comboBox id=\"{0}\" label=\"{1}\" sizeString=\"{2}\" getText=\"{3}\" onChange=\"{4}\" screentip=\"{5}\" supertip=\"{6}\">", id, label, width, get, set, tip, more));
            for (int i = 0; i < items.Length; i++) s.AppendFormat("<item id=\"{0}{1}\" label=\"{2}\"/>", id, i, items[i]);
            return s.Append("</comboBox>").ToString();
        }

        static string Group(string id, string label, params string[] parts)
        {
            return "<group id=\"" + id + "\" label=\"" + label + "\" autoScale=\"true\">" + string.Concat(parts) + "</group>";
        }

        public static string Xml()
        {
            var symbols = new StringBuilder("<menu id=\"nSymbols\" label=\"記号\" itemSize=\"large\" screentip=\"訓点の記号\" supertip=\"読みと送りの区切り、2列に折る印、注番号などを入れます。\">");
            for (int i = 0; i < Symbols.All.Length; i++)
                symbols.AppendFormat("<button id=\"s{0}\" label=\"{1}　{2}\" description=\"{3}\" tag=\"text|{1}|{1}\" getImage=\"GetImage\" onAction=\"OnSymbol\"/>", i, Symbols.All[i][0], Symbols.All[i][1], Symbols.All[i][2]);
            symbols.Append("</menu>");
            var more = new StringBuilder("<menu id=\"kMore\" label=\"ほかの点\" itemSize=\"normal\">");
            foreach (var v in new[] { "㆖㆑,上レ点", "㆙,甲点", "㆚,乙点", "㆛,丙点", "㆜,丁点", "㆙㆑,甲レ点", "㆝,天点", "㆞,地点", "㆟,人点", "㆝㆑,天レ点" }) more.Append(Kaeri(v.Split(',')[0], v.Split(',')[1], false));
            more.Append("</menu>");

            return "<customUI xmlns=\"http://schemas.microsoft.com/office/2009/07/customui\" onLoad=\"OnRibbon\"><ribbon><tabs><tab id=\"kuntenTab\" label=\"訓読文\" insertAfterMso=\"TabHome\">"
                + Group("gStart", "はじめる",
                    Button("iImport", "取り込み", "text|取込", "OnImport", true, "白文と書き下し文から作る", "白文と書き下し文を入れると、返り点・送り仮名・読み仮名の付いた文章を作って、文書に入れます。"),
                    Button("frameNew", "枠を入れる", "frame|new", "OnFrame", true, "訓点の枠を入れる", "縦書きのテキストボックスか表1マスを、型を選んで入れます。書体と左揃えも設定します。"),
                    Button("frameFit", "枠に合わせる", "frame|fit", "OnFrame", false, "今ある枠に合わせる", "カーソルのあるテキストボックスや表のマスの大きさに、文字の大きさと改行を合わせます。"),
                    Button("frameWide", "枠を広げる", "||枠を広げる", "OnCommand", false, "文章が入るまで枠を広げる", "入りきらない文章が全部見えるまで、枠を横へ1列ずつ広げます。"),
                    Button("tText", "文字で打つ", "text|文字", "OnText", false, "横書きの欄で打つ", "変換中の字が重なって見にくいときに使います。普通の欄で打ってから、まとめて入れます。文章を選んで押すと、その文章を直せます。"))
                + Group("gKaeri", "返り点（カーソルのそばの漢字に付く）",
                    Kaeri("㆑", "レ点", true), Kaeri("㆒", "一点", true), Kaeri("㆓", "二点", true),
                    Kaeri("㆔", "三点", false), Kaeri("㆕", "四点", false), Kaeri("㆒㆑", "一レ点", false),
                    Kaeri("㆖", "上点", false), Kaeri("㆗", "中点", false), Kaeri("㆘", "下点", false),
                    more.ToString(), Kaeri("㆐", "合符", false), Kaeri("", "点を消す", false),
                    "<toggleButton id=\"kBox\" label=\"クリックで候補\" getPressed=\"GetBox\" onAction=\"OnBox\" screentip=\"クリックで候補を出す\" supertip=\"訓点の文字をクリックしたときだけ、返り点の候補と、読み仮名・送り仮名の欄が半透明の箱で出ます。入力やカーソルの移動では出ません。印刷にも出ません。\"/>",
                    Button("kKeys", "キーで選ぶ (F2)", "text|F2", "OnKeyBox", false, "キーで選ぶ（F2）", "訓点の文字の中でF2を押すと候補が出て、青い文字のキー1つで選べます。"))
                + Group("gKana", "仮名と記号",
                    Button("nOkuri", "送り仮名 (F3)", "kana|送り|送り仮名", "OnCommand", true, "送り仮名にする（F3）", "ひらがなで打った直後に押すとカタカナになります。続けて押すと、読みと送りの区切りが1字ずつ動きます。範囲を選んで押すと、まとめて変わります。"),
                    Button("nYomi", "読み仮名に戻す", "kana|よみ|読み仮名", "OnCommand", false, "読み仮名にする", "カーソルの字の仮名をひらがな（読み仮名）に戻します。"),
                    symbols.ToString(),
                    Button("nLine", "傍線", "text|＿|傍線", "OnCommand", false, "傍線を引く", "選んだ文字の右に傍線を引きます。もう一度押すと消えます。"))
                + Group("gLook", "文字と行",
                    "<box id=\"lFace\" boxStyle=\"horizontal\">" + Toggle("lMin", "明朝", WordOps.Mincho) + Toggle("lGot", "ゴシック", WordOps.Gothic) + "</box>",
                    "<box id=\"lSizes\" boxStyle=\"horizontal\">" + Combo("lSize", "大きさ", "10.5", "GetSize", "OnSize", "文字の大きさ", "数字で打つこともできます。選んだ文章があればその段落、なければ枠の全体が変わり、行の間隔も一緒に変わります。", new[] { "9", "10", "10.5", "11", "12", "14", "16", "18", "20", "24", "28", "36" })
                        + Button("lUp", "大", "||大きく", "OnLayout", false, "文字を大きくする", "1段ずつ大きくします。行の間隔も一緒に変わります。") + Button("lDown", "小", "||小さく", "OnLayout", false, "文字を小さくする", "1段ずつ小さくします。行の間隔も一緒に変わります。") + "</box>",
                    Combo("lPitch", "行の間隔", "もっとひろい", "GetPitch", "OnPitch", "行（縦の列）の間隔", "名前から選ぶか、ptの数字で打ちます。選んだ文章があればその段落、なければ枠の全体が変わります。", new[] { "せまい", "標準", "ひろい", "もっとひろい" }))
                + Group("gSpace", "改行と空白",
                    Button("bBreak", "列を切る", "text|改行|列を切る", "OnLayout", true, "ここで次の列へ送る", "カーソルの所で列を切り、続きを次の列へ送ります。漢字と仮名の間で押しても、まとまりの後ろで切ります。"),
                    Button("bHead", "列の頭を空ける", "text|↓字|列の頭", "OnLayout", true, "この列の頭を1字分空ける", "カーソルのある列の頭に、空白を1字分入れます。押した回数だけ空きます。範囲を選ぶと、改行で始まる列の頭がまとめて空きます。"),
                    Button("bSpace", "空白を1字入れる", "||空白|1", "OnLayout", false, "空白を1字分入れる", "カーソルの所に、漢字1字と同じ大きさの空白を入れます。並びは崩れません。"),
                    "<menu id=\"bShift\" label=\"段落の字下げ\" itemSize=\"normal\" screentip=\"段落の全部の列を下げる\" supertip=\"文章の長さや枠の大きさが変わっても、すべての列が下がったままになります。\">"
                        + Button("bIn", "段落を1字下げる", "||字下げ|1", "OnLayout", false, "段落の全部の列を1字下げる", "押した回数だけ下がります。") + Button("bOut", "1字分戻す", "||字下げ|-1", "OnLayout", false, "下げた段落を1字分戻す", "押した回数だけ戻ります。") + "</menu>",
                    Button("bClear", "改行と空白を消す", "||改行と空白を消す", "OnLayout", false, "改行と空白を消す", "選んだ範囲の改行と空白を消します。選んでいなければ、カーソルのある段落の全部を消します。"))
                + Group("gCheck", "点検と説明",
                    Button("tCheck", "点検", "text|点検", "OnInspect", true, "点検して直す", "左揃えでない段落、列末で分かれた仮名、重なって出る仮名、並びを崩す空白、書体の違う字を探して直します。"),
                    Button("tUndo", "元に戻す", "||元に戻す", "OnCommand", false, "元に戻す（Ctrl+Z）", "直前の操作を1つ取り消します。このタブのボタンの操作は、1回で元に戻ります。"),
                    Button("tHelp", "取説", "text|？", "OnHelp", false, "取説を開く", "打ち方と困ったときの直し方です。"))
                + "</tab></tabs></ribbon></customUI>";
        }
    }
}
