// 訓点フォントと訓読文アドインを入れる・外すプログラム。管理者の権限は使わず、今の利用者の分だけを変える。
// このソースから2つのexeを作る。UNINSTALL を付けると外すほう、付けないと入れるほう（中に payload.zip を持つ）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle(Kunten.Setup.Name)]
[assembly: AssemblyProduct(Kunten.Setup.Name)]
[assembly: AssemblyDescription(Kunten.Setup.Title)]
[assembly: AssemblyCopyright("フォントは SIL Open Font License 1.1、アドインは MIT License")]
[assembly: AssemblyVersion(Kunten.Setup.Version + ".0")]
[assembly: AssemblyFileVersion(Kunten.Setup.Version + ".0")]

namespace Kunten
{
    /// <summary>うまくいかなかったことを、利用者に伝わる文で持つ。</summary>
    public class SetupException : Exception { public SetupException(string m) : base(m) { } }

    public static class Setup
    {
        public const string Name = "訓点フォントと訓読文アドイン", Version = "1.0.0", Uninstaller = "KuntenUninstall.exe";
#if UNINSTALL
        public static readonly bool Removing = true; public const string Title = Name + " を外す";
#else
        public static readonly bool Removing = false; public const string Title = Name + " を入れる";
#endif
        const string Id = "{7E3B0C52-6D0A-4C35-9E1B-2F5A8D41C7A6}", ProgId = "KuntenWord.AddIn";
        const string FontKey = @"Software\Microsoft\Windows NT\CurrentVersion\Fonts", AddInKey = @"Software\Microsoft\Office\Word\Addins\" + ProgId;
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KuntenWord", ClassKey = @"Software\Classes\";

        static string Local { get { return Environment.GetEnvironmentVariable("LOCALAPPDATA"); } }
        public static string Dir { get { return Path.Combine(Local, "KuntenWord"); } }
        static string FontDir { get { return Path.Combine(Local, @"Microsoft\Windows\Fonts"); } }
        public static string Manual { get { return Path.Combine(Dir, "取説.pdf"); } }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int AddFontResourceW(string file);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool RemoveFontResourceW(string file);
        [DllImport("user32.dll")] static extern bool SendNotifyMessageW(IntPtr h, int m, IntPtr w, IntPtr l);

        /// <summary>始める前に止めるべきことがあれば、その文を返す。</summary>
        public static string Blocked()
        {
            int me = Process.GetCurrentProcess().SessionId, build = 0;
            if (Process.GetProcessesByName("WINWORD").Any(p => p.SessionId == me)) return "Wordが開いています。文書を保存してWordをすべて閉じてから、もう一度押してください。";
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                if (!Removing && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out build) && build < 17763)
                    return "この版のWindowsでは、管理者の権限なしにフォントを入れられません。ZIP版を使ってください。";
            return null;
        }
        public static bool HasWord()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe")) return k != null;
        }

        static string Hash(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)); }
        static bool Same(string file, byte[] b) { try { return File.Exists(file) && Hash(File.ReadAllBytes(file)) == Hash(b); } catch (IOException) { return false; } }
        static bool Is(string path, string stem) { return path != null && Regex.IsMatch(Path.GetFileNameWithoutExtension(path), "^" + Regex.Escape(stem) + @"([_ (]+\d+\)?)?$", RegexOptions.IgnoreCase); }
        static void Release(string file) { for (int i = 0; i < 50 && RemoveFontResourceW(file); i++) { } }
        static bool TryDelete(string file) { try { File.Delete(file); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } }
        static void Tell() { SendNotifyMessageW((IntPtr)0xFFFF, 0x1D, IntPtr.Zero, IntPtr.Zero); }      // WM_FONTCHANGE

#if !UNINSTALL
        /// <summary>入れる。したことを1行ずつ log に足す。すべて入ったら true。</summary>
        public static bool Install(List<string> log)
        {
            bool ok = true; var files = new List<string>(); var fonts = new List<string>();
            using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"), ZipArchiveMode.Read))
            {
                Directory.CreateDirectory(Dir);
                foreach (var e in zip.Entries.Where(x => !x.FullName.StartsWith("fonts/")))
                {
                    string to = Path.Combine(Dir, e.FullName.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.WriteAllBytes(to, Read(e)); files.Add(e.FullName.Replace('/', '\\'));
                }
                // フォント: files.txt の1行が「ファイル名 タブ 書体の名前」
                foreach (var line in Text(zip.GetEntry("fonts/files.txt")).Split('\n').Select(x => x.Trim()).Where(x => x != ""))
                {
                    var p = line.Split('\t');
                    try { fonts.Add(PutFont(p[0], p[1], Read(zip.GetEntry("fonts/" + p[0])), log)); }
                    catch (Exception e) { ok = false; log.Add("× " + p[1] + " を入れられませんでした。" + e.Message); }
                }
            }
            Tell();
            try { Register(); log.Add("○ Word用のアドイン「訓読文」を入れました"); }
            catch (Exception e) { ok = false; log.Add("× アドインを登録できませんでした。学校や職場のPCでは、管理者が禁止していることがあります。フォントだけでも使えます。" + e.Message); }
            File.WriteAllLines(Path.Combine(Dir, "files.txt"), files);
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                string exe = Path.Combine(Dir, Uninstaller);
                k.SetValue("DisplayName", Name); k.SetValue("DisplayVersion", Version); k.SetValue("DisplayIcon", exe);
                k.SetValue("InstallLocation", Dir); k.SetValue("UninstallString", "\"" + exe + "\""); k.SetValue("QuietUninstallString", "\"" + exe + "\" /silent");
                k.SetValue("EstimatedSize", (int)(files.Sum(f => new FileInfo(Path.Combine(Dir, f)).Length) / 1024) + 8500, RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("Fonts", fonts.ToArray(), RegistryValueKind.MultiString);
            }
            return ok;
        }
        static byte[] Read(ZipArchiveEntry e) { using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); } }
        static string Text(ZipArchiveEntry e) { using (var r = new StreamReader(e.Open())) return r.ReadToEnd(); }

        /// <summary>フォントを1つ入れる。返すのは控えの1行（書体の名前 タブ 場所 タブ このプログラムが入れたなら1）。</summary>
        static string PutFont(string file, string face, byte[] data, List<string> log)
        {
            string value = face + " (TrueType)", stem = Path.GetFileNameWithoutExtension(file), kept = Kept().Where(x => x.Mine).Select(x => x.Path).FirstOrDefault(x => Is(x, stem));
            using (var all = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"))
                foreach (var n in all.GetValueNames())
                {
                    string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), all.GetValue(n) as string ?? "");
                    if (!Is(p, stem)) continue;
                    if (Same(p, data)) { log.Add("○ " + face + " は、同じ版が全員用に入っていました"); return face + "\t" + p + "\t0"; }
                    log.Add("！ " + face + " の別の版が、このPCの全員用に入っています。並びがおかしいときは、Windowsの「設定」→「フォント」でその版を消してください");
                }
            using (var k = Registry.CurrentUser.CreateSubKey(FontKey))
            {
                var old = k.GetValueNames().Where(n => n == value || Is(k.GetValue(n) as string, stem)).ToDictionary(n => n, n => k.GetValue(n) as string);
                string now = old.Values.FirstOrDefault(p => Same(p, data));
                if (now != null)
                {
                    log.Add("○ " + face + " は、同じ版が入っていました"); return face + "\t" + now + "\t" + (string.Equals(now, kept, StringComparison.OrdinalIgnoreCase) ? "1" : "0");
                }
                Directory.CreateDirectory(FontDir);
                foreach (var p in old.Values) { Release(p); if (Path.GetDirectoryName(p).Equals(FontDir, StringComparison.OrdinalIgnoreCase)) TryDelete(p); }
                // 前の版のファイルがほかのアプリに使われていて消せないときは、別の名前で置く
                string to = null;
                for (int i = 0; to == null; i++) { string p = Path.Combine(FontDir, i == 0 ? file : stem + "_" + i + ".ttf"); if (!File.Exists(p) || TryDelete(p)) to = p; }
                File.WriteAllBytes(to, data);
                foreach (var n in old.Keys) k.DeleteValue(n, false);
                k.SetValue(value, to);
                if (AddFontResourceW(to) == 0) throw new SetupException("Windowsがフォントを受け取りませんでした。");
                log.Add("○ " + face + (old.Count > 0 ? " を新しい版に入れ替えました" : " を入れました"));
                return face + "\t" + to + "\t1";
            }
        }
        /// <summary>Wordのアドインとして登録する（導入.cmd と同じ内容）。</summary>
        static void Register()
        {
            string dll = Path.Combine(Dir, "KuntenWord.dll"), url = "file:///" + dll.Replace('\\', '/'); var name = AssemblyName.GetAssemblyName(dll);
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
                {
                    root.DeleteSubKeyTree(ClassKey + @"CLSID\" + Id, false);
                    using (var c = root.CreateSubKey(ClassKey + @"CLSID\" + Id))
                    {
                        c.SetValue("", ProgId); c.CreateSubKey("ProgId").SetValue("", ProgId); c.CreateSubKey(@"Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}").Close();
                        using (var s = c.CreateSubKey("InprocServer32"))
                        {
                            s.SetValue("", "mscoree.dll"); s.SetValue("ThreadingModel", "Both");
                            foreach (var t in new[] { s, s.CreateSubKey(name.Version.ToString()) })
                            { t.SetValue("Class", "Kunten.AddIn"); t.SetValue("Assembly", name.FullName); t.SetValue("RuntimeVersion", "v4.0.30319"); t.SetValue("CodeBase", url); }
                        }
                    }
                }
            using (var k = Registry.CurrentUser.CreateSubKey(ClassKey + ProgId)) { k.SetValue("", ProgId); k.CreateSubKey("CLSID").SetValue("", Id); }
            using (var k = Registry.CurrentUser.CreateSubKey(AddInKey))
            { k.SetValue("FriendlyName", "訓読文"); k.SetValue("Description", "白文と書き下し文の取り込み、返り点、縦書きの枠"); k.SetValue("LoadBehavior", 3, RegistryValueKind.DWord); }
        }
#endif
        public class FontNote { public string Face, Path; public bool Mine; }
        public static List<FontNote> Kept()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                return ((k == null ? null : k.GetValue("Fonts") as string[]) ?? new string[0]).Select(x => x.Split('\t')).Where(x => x.Length == 3).Select(x => new FontNote { Face = x[0], Path = x[1], Mine = x[2] == "1" }).ToList();
        }

        /// <summary>外す。自分が置いたファイルだけを消し、知らないファイルが残っていればフォルダーごと残す。</summary>
        public static bool Remove(bool fonts, List<string> log)
        {
            var left = new List<string>(); var notes = Kept();
            Registry.CurrentUser.DeleteSubKeyTree(AddInKey, false); Registry.CurrentUser.DeleteSubKeyTree(ClassKey + ProgId, false);
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view)) root.DeleteSubKeyTree(ClassKey + @"CLSID\" + Id, false);
            string list = Path.Combine(Dir, "files.txt"), self = Assembly.GetExecutingAssembly().Location;
            foreach (var f in (File.Exists(list) ? File.ReadAllLines(list) : new[] { "KuntenWord.dll", "取説.pdf" }).Concat(new[] { "files.txt" }))
            {
                string p = Path.GetFullPath(Path.Combine(Dir, f));
                if (!p.StartsWith(Dir + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(p)) continue;
                if (p.Equals(self, StringComparison.OrdinalIgnoreCase))
                    // 動いている自分は消せないが、移すことはできる。一時フォルダーへ移して、置き場所を空にする
                    try { File.Move(p, Path.Combine(Path.GetTempPath(), "KuntenUninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe")); } catch (IOException) { left.Add(p); }
                else if (!TryDelete(p)) left.Add(p);
            }
            if (Directory.Exists(Dir))
                foreach (var d in Directory.GetDirectories(Dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length).Concat(new[] { Dir }))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) try { Directory.Delete(d); } catch (IOException) { }
            log.Add("○ Word用のアドイン「訓読文」を外しました");
            using (var k = Registry.CurrentUser.CreateSubKey(FontKey))
                foreach (var n in notes)
                {
                    if (!fonts || !Path.GetDirectoryName(n.Path).Equals(FontDir, StringComparison.OrdinalIgnoreCase)) { log.Add("・" + n.Face + " は残しました"); continue; }
                    Release(n.Path);
                    foreach (var v in k.GetValueNames().Where(v => string.Equals(k.GetValue(v) as string, n.Path, StringComparison.OrdinalIgnoreCase))) k.DeleteValue(v, false);
                    // 入れ替えのときに使われていて消せなかった前の版が、別の名前で残っていれば一緒に消す
                    string stem = Regex.Replace(Path.GetFileNameWithoutExtension(n.Path), @"_\d+$", ""); var used = k.GetValueNames().Select(v => k.GetValue(v) as string).ToList();
                    foreach (var p in Directory.GetFiles(FontDir, stem + "*.ttf").Where(p => Is(p, stem) && !used.Contains(p, StringComparer.OrdinalIgnoreCase))) { Release(p); if (!TryDelete(p)) left.Add(p); }
                    log.Add("○ " + n.Face + " を外しました");
                }
            Tell();
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            if (left.Count > 0) log.Add("！ ほかのアプリが使っていて、次のファイルが残りました。サインインし直してから消せます。\n" + string.Join("\n", left));
            else if (Directory.Exists(Dir)) log.Add("！ 後から置かれたファイルがあるので、次のフォルダーは残しました。\n" + Dir);
            return left.Count == 0;
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("/silent"))
            {
                // 画面を出さずに行う。終わりの値は、0 すべてできた、1 一部できなかった、2 始められなかった
                var log = new List<string>(); int code; string why = Blocked();
                try { if (why != null) { log.Add(why); code = 2; } else code = (Removing ? Remove(args.Contains("/fonts") || Kept().Any(x => x.Mine), log) : TryInstall(log)) ? 0 : 1; }
                catch (Exception e) { log.Add(e.Message); code = 1; }
                foreach (var a in args.Where(a => a.StartsWith("/log:"))) File.WriteAllLines(a.Substring(5), log);
                return code;
            }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window()); return 0;
        }
        public static bool TryInstall(List<string> log)
        {
#if UNINSTALL
            return false;
#else
            return Install(log);
#endif
        }
    }

    /// <summary>1つだけの窓。始める前・終わった後で、文とボタンを替える。</summary>
    public class Window : Form
    {
        readonly Label head = new Label(), body = new Label(); readonly CheckBox fonts = new CheckBox(); readonly Button go = new Button(), stop = new Button(), help = new Button(); readonly LinkLabel terms = new LinkLabel();
        const int Wide = 470;

        public Window()
        {
            Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
            Text = Setup.Title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch (ArgumentException) { }
            var all = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(20, 16, 20, 14) };
            head.AutoSize = true; head.Font = new Font(Font.FontFamily, Font.Size * 1.4f, FontStyle.Bold); head.ForeColor = Color.FromArgb(31, 63, 119); head.Margin = new Padding(0, 0, 0, 10);
            body.AutoSize = true; body.MaximumSize = new Size(Wide, 0); body.MinimumSize = new Size(Wide, 0); body.Margin = new Padding(0, 0, 0, 10);
            fonts.AutoSize = true; fonts.MaximumSize = new Size(Wide, 0); fonts.Margin = new Padding(0, 0, 0, 12); fonts.Visible = Setup.Removing;
            terms.AutoSize = true; terms.Margin = new Padding(0, 0, 0, 12); terms.Visible = !Setup.Removing; terms.Text = "ライセンスを見る（フォントは SIL OFL 1.1、アドインは MIT）"; terms.LinkClicked += (s, e) => ShowTerms();
            var row = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, MinimumSize = new Size(Wide, 0), Margin = new Padding(0) };
            foreach (var b in new[] { stop, go, help }) { b.AutoSize = true; b.MinimumSize = new Size(96, 30); b.Margin = new Padding(8, 0, 0, 0); b.UseVisualStyleBackColor = true; row.Controls.Add(b); }
            foreach (Control c in new Control[] { head, body, fonts, terms, row }) all.Controls.Add(c);
            Controls.Add(all); AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; AcceptButton = go; CancelButton = stop;
            stop.Text = "やめる"; stop.Click += (s, e) => Close(); go.Click += (s, e) => Go(); help.Visible = false; help.Text = "取説を開く"; help.Click += (s, e) => { try { Process.Start(Setup.Manual); } catch (Exception x) { body.Text = x.Message; } };
            if (Setup.Removing)
            {
                var kept = Setup.Kept(); fonts.Enabled = kept.Count > 0; fonts.Checked = kept.Any(x => x.Mine);
                head.Text = "訓読文アドインを外します"; go.Text = "外す";
                body.Text = "作ったWordの文書は消えません。フォントも外すと、訓点フォントで作った文書は、このPCでは並びが崩れて見えます。";
                fonts.Text = kept.Count == 0 ? "フォントは、このプログラムでは入れていません" : "フォントも外す（" + string.Join("、", kept.Select(x => x.Face)) + "）" + (kept.Any(x => x.Mine) ? "" : "　※前から入っていたもの");
            }
            else
            {
                head.Text = Setup.Name + " " + Setup.Version; go.Text = "入れる";
                body.Text = "次のものを、今サインインしている人の分として入れます。管理者の権限は要りません。\n\n・フォント2書体（訓点UD明朝、訓点UDゴシック）\n・Windows版Word用のアドイン（「訓読文」タブ）と取説\n\n"
                    + (Setup.HasWord() ? "Wordを開いていたら、先に文書を保存して閉じてください。\n" : "このPCにはWordが見つかりません。フォントは使えます。アドインは、Windows版のWordを入れると働きます。\n") + "外すときは、Windowsの「設定」→「アプリ」から外せます。";
            }
        }

        void Go()
        {
            string why = Setup.Blocked(); if (why != null) { body.Text = why; body.ForeColor = Color.Firebrick; return; }
            body.ForeColor = ForeColor; go.Enabled = stop.Enabled = false; body.Text = "しばらくお待ちください…"; Update();
            var log = new List<string>(); bool ok;
            try { ok = Setup.Removing ? Setup.Remove(fonts.Checked, log) : Setup.TryInstall(log); }
            catch (Exception e) { ok = false; log.Add("× " + e.Message); }
            head.Text = Setup.Removing ? "外しました" : ok ? "入りました" : "一部を入れられませんでした";
            body.Text = string.Join("\n", log) + (Setup.Removing ? "" : ok ? "\n\nWordを開くと、「ホーム」の隣に「訓読文」タブが出ます。" : "\n\nPCを再起動してもう一度試すか、ZIP版を使ってください。");
            fonts.Visible = terms.Visible = go.Visible = false; help.Visible = !Setup.Removing && File.Exists(Setup.Manual); stop.Enabled = true; stop.Text = "閉じる"; AcceptButton = stop;
        }

        void ShowTerms()
        {
#if !UNINSTALL
            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.White };
            using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"), ZipArchiveMode.Read))
                box.Text = string.Join("\r\n\r\n==========\r\n\r\n", zip.Entries.Where(e => e.FullName.StartsWith("ライセンス/") && Regex.IsMatch(e.Name, "^(ライセンスについて|LICENSE|OFL-.*)\\.txt$")).OrderBy(e => e.Name.StartsWith("ラ") ? 0 : 1)
                    .Select(e => { using (var r = new StreamReader(e.Open())) return Regex.Replace(r.ReadToEnd(), "\r?\n", "\r\n"); }));
            var f = new Form { Text = "ライセンス", Size = new Size(680, 560), StartPosition = FormStartPosition.CenterParent, Font = Font, Icon = Icon }; f.Controls.Add(box); box.Select(0, 0); f.Show(this);
#endif
        }
    }
}
