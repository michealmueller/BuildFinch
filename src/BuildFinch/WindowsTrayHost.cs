using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;

namespace BuildFinch;

// Avalonia's portable tray API exposes neither a Windows GUID nor a shell registration result.
// Use the existing window's message loop and the same NativeMenu model on Windows.
sealed class WindowsTrayHost(Window window) : ITrayHost
{
    const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    const uint MessageFlag = 1, IconFlag = 2, TipFlag = 4, GuidFlag = 0x20, ShowTip = 0x80;
    internal const uint Callback = 0x8000 + 0x514;
    const int Select = 0x400, KeySelect = 0x401, ContextMenu = 0x7b, LeftUp = 0x202, RightUp = 0x205;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Identity;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    static extern bool Notify(uint operation, ref IconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint ExtractIconEx(string file, int index, nint large, out nint small, uint count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(nint menu, uint flags, nuint id, string? label);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint reserved);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    // Windows binds a tray GUID to a binary path. Updates in place keep their identity.
    // A second portable location must not try to claim the original registration.
    internal static Guid IdentityFor(string executable)
    {
        var bytes = Encoding.UTF8.GetBytes("org.quantumops.desktop.tray/" +
            Path.GetFullPath(executable).ToUpperInvariant());
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }

    IconData data;
    uint taskbarCreated;
    bool hooked, disposed, version4, menuOpen;
    NativeMenu? menu;
    Action? restore;
    public bool NativeWindows => true;
    public event Action? Restarted;

    public bool Register(NativeMenu source, Action show, string tooltip)
    {
        if (disposed || window.TryGetPlatformHandle() is not { Handle: not 0 } handle ||
            Environment.ProcessPath is not { } executable) return false;
        if (!hooked)
        {
            taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            if (taskbarCreated == 0) return false;
            Win32Properties.AddWndProcHookCallback(window, WindowProc);
            hooked = true;
        }
        if (data.Icon == 0)
        {
            ExtractIconEx(executable, 0, 0, out var icon, 1);
            if (icon == 0) return false;
            data = new IconData
            {
                Size = (uint)Marshal.SizeOf<IconData>(), Identity = IdentityFor(executable),
                Id = 1, Message = Callback, Icon = icon, Info = "", InfoTitle = "",
                Flags = MessageFlag | IconFlag | TipFlag | GuidFlag | ShowTip
            };
        }
        data.Window = handle.Handle;
        menu = source;
        restore = show;
        data.Tip = FormatTip(tooltip);
        // A duplicate TaskbarCreated broadcast may arrive after the timer repaired the icon.
        if (!Notify(Add, ref data) && !Notify(Modify, ref data)) return false;
        data.Version = 4;
        version4 = Notify(SetVersion, ref data);
        return true;
    }

    static string FormatTip(string text) => text.Length <= 127 ? text : text[..126] + "…";

    public bool Check(string tooltip)
    {
        if (disposed || data.Icon == 0) return false;
        data.Tip = FormatTip(tooltip);
        // NIM_MODIFY tests registration even when the user keeps the icon in overflow.
        return Notify(Modify, ref data);
    }

    nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (disposed) return 0;
        if (message == taskbarCreated)
        {
            Dispatcher.UIThread.Post(() => { if (!disposed) Restarted?.Invoke(); });
            return 0;
        }
        if (message != Callback) return 0;
        handled = true;
        var code = (int)lParam & 0xffff;
        if (version4 ? code is Select or KeySelect : code == LeftUp)
            Dispatcher.UIThread.Post(() => { if (!disposed) restore?.Invoke(); });
        else if (version4 ? code == ContextMenu : code == RightUp)
        {
            Point anchor = new() { X = (short)wParam, Y = (short)(wParam >> 16) };
            if (!version4 || anchor.X == -1 && anchor.Y == -1) GetCursorPos(out anchor);
            Dispatcher.UIThread.Post(() => ShowMenu(anchor));
        }
        return 0;
    }

    internal static bool Populate(nint target, NativeMenu source, List<NativeMenuItem> commands)
    {
        const uint Separator = 0x800, Disabled = 3, Popup = 0x10;
        foreach (var entry in source.Items)
        {
            if (entry is NativeMenuItemSeparator)
            {
                if (!AppendMenu(target, Separator, 0, null)) return false;
                continue;
            }
            if (entry is not NativeMenuItem item || !item.IsVisible) continue;
            var text = item.Header?.Replace("&", "&&");
            uint flags = item.IsEnabled ? 0 : Disabled;
            if (item.Menu is { } child)
            {
                var submenu = CreatePopupMenu();
                if (submenu == 0) return false;
                if (Populate(submenu, child, commands) && AppendMenu(target, flags | Popup, (nuint)submenu, text))
                    continue;
                DestroyMenu(submenu);
                return false;
            }
            commands.Add(item);
            if (!AppendMenu(target, flags, (nuint)commands.Count, text)) return false;
        }
        return true;
    }

    void ShowMenu(Point point)
    {
        if (disposed || menuOpen || menu == null) return;
        var root = CreatePopupMenu();
        if (root == 0) return;
        menuOpen = true;
        List<NativeMenuItem> commands = [];
        int selection;
        try
        {
            if (!Populate(root, menu, commands)) return;
            SetForegroundWindow(data.Window);
            const uint ReturnCommand = 0x100, RightButton = 2;
            selection = TrackPopupMenuEx(root, ReturnCommand | RightButton, point.X, point.Y, data.Window, 0);
            PostMessage(data.Window, 0, 0, 0);
        }
        finally
        {
            DestroyMenu(root);
            menuOpen = false;
        }
        if (disposed || selection < 1 || selection > commands.Count) return;
        var item = commands[selection - 1];
        if (item.IsEnabled) ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (hooked) Win32Properties.RemoveWndProcHookCallback(window, WindowProc);
        if (data.Icon == 0) return;
        Notify(Delete, ref data);
        DestroyIcon(data.Icon);
        data.Icon = 0;
    }
}
