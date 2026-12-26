// WordとつながるためのCOMの定義と、Windowsの関数。相互運用ライブラリを要らなくするため、必要なものだけここに書く。
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("KuntenWord")]
[assembly: System.Reflection.AssemblyDescription("訓点フォント用のWordアドイン")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: ComVisible(false)]

namespace Kunten
{
    [ComImport, Guid("B65AD801-ABAF-11D0-BB8B-00A0C90F2744"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IDTExtensibility2
    {
        [DispId(1)] void OnConnection([MarshalAs(UnmanagedType.IDispatch)] object app, int mode, [MarshalAs(UnmanagedType.IDispatch)] object addIn, [MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
        [DispId(2)] void OnDisconnection(int mode, [MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
        [DispId(3)] void OnAddInsUpdate([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
        [DispId(4)] void OnStartupComplete([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
        [DispId(5)] void OnBeginShutdown([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
    }

    [ComImport, Guid("000C0396-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IRibbonExtensibility
    {
        [DispId(1)] [return: MarshalAs(UnmanagedType.BStr)] string GetCustomUI([MarshalAs(UnmanagedType.BStr)] string ribbonId);
    }

    /// <summary>Wordの出来事のうち、使うものだけ（ApplicationEvents4）。</summary>
    [ComVisible(true), Guid("00020A01-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IWordEvents
    {
        [DispId(11)] void WindowDeactivate([MarshalAs(UnmanagedType.IDispatch)] object doc, [MarshalAs(UnmanagedType.IDispatch)] object window);
        [DispId(12)] void WindowSelectionChange([MarshalAs(UnmanagedType.IDispatch)] object selection);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class WordEvents : IWordEvents
    {
        public Action SelectionChanged, Deactivated;
        public void WindowDeactivate(object doc, object window) { try { Deactivated(); } catch { } }
        public void WindowSelectionChange(object selection) { try { SelectionChanged(); } catch { } }
    }

    static class Native
    {
        public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MouseInfo { public Point At; public IntPtr Window; }
        [StructLayout(LayoutKind.Sequential)] public struct GuiThreadInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Rect CaretRect; }

        [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int id, HookProc f, IntPtr module, int thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] public static extern int GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern int MapVirtualKey(int code, int type);
        [StructLayout(LayoutKind.Sequential)] public struct Message { public IntPtr Window; public int Id; public IntPtr W, L; public int Time; public Point At; public int Extra; }
        [DllImport("user32.dll")] public static extern int GetMessageW(out Message m, IntPtr h, int from, int to);
        [DllImport("user32.dll")] public static extern bool TranslateMessage(ref Message m);
        [DllImport("user32.dll")] public static extern IntPtr DispatchMessageW(ref Message m);
        [DllImport("user32.dll")] public static extern void PostQuitMessage(int code);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(int thread, ref GuiThreadInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder name, int length);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("imm32.dll")] public static extern IntPtr ImmAssociateContext(IntPtr h, IntPtr context);
        [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr h);
        [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr h, IntPtr context);
        [DllImport("imm32.dll", CharSet = CharSet.Unicode)] public static extern int ImmGetCompositionStringW(IntPtr context, int index, byte[] buffer, int length);

        /// <summary>Wordの文章を表示している窓か（リボンや目盛り、スクロールバーではないか）。</summary>
        public static bool IsPage(IntPtr h)
        {
            var name = new StringBuilder(16);
            GetClassNameW(h, name, name.Capacity);
            return name.ToString() == "_WwG";
        }

        public static GuiThreadInfo ThreadInfo()
        {
            var g = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            GetGUIThreadInfo(GetCurrentThreadId(), ref g);
            return g;
        }

        /// <summary>日本語入力の変換の途中か。</summary>
        public static bool Composing()
        {
            IntPtr h = ThreadInfo().Focus, c = ImmGetContext(h);
            if (c == IntPtr.Zero) return false;
            try { return ImmGetCompositionStringW(c, 8, null, 0) > 0; } finally { ImmReleaseContext(h, c); }
        }
    }

    /// <summary>リボンに渡す絵の形式への変換。</summary>
    sealed class PictureConverter : AxHost
    {
        PictureConverter() : base("59EE46BA-677D-4d20-BF10-8D8067CB8B33") { }
        public static object Convert(Image i) { return GetIPictureDispFromPicture(i); }
    }

    sealed class WindowHandle : IWin32Window
    {
        readonly IntPtr h;
        public WindowHandle(IntPtr h) { this.h = h; }
        public IntPtr Handle { get { return h; } }
    }

    /// <summary>利用者に見せる失敗。</summary>
    public sealed class KuntenException : Exception { public KuntenException(string m) : base(m) { } }
}
