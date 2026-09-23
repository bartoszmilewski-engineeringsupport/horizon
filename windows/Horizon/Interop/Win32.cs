using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Horizon.Interop;

/// <summary>
/// The two window tricks the card needs.
///
/// On Linux these cost an X11 detour each - _NET_WM_STATE_BELOW and STICKY for
/// pinning, XMoveWindow for placement - because Wayland refuses both. Windows
/// gives the second one away (Window.Left/Top just works) and asks only for
/// SetWindowPos for the first.
/// </summary>
public static class Win32
{
    private static readonly IntPtr HwndBottom = new(1);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const int WmWindowPosChanging = 0x0046;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X, Y, Cx, Cy;
        public uint Flags;
    }

    /// <summary>
    /// Pin the card below every other window, or release it.
    ///
    /// One SetWindowPos is not enough: anything that activates the window - a
    /// click on the card itself - lifts it back to the top, so the window also
    /// has to rewrite every WM_WINDOWPOSCHANGING while it is pinned.
    /// </summary>
    public static void PinToDesktop(Window window, bool pinned)
    {
        var source = (HwndSource?)PresentationSource.FromVisual(window);
        if (source is null) return;

        source.RemoveHook(KeepAtBottom);
        if (!pinned)
        {
            window.Topmost = false;
            return;
        }

        window.Topmost = false;
        source.AddHook(KeepAtBottom);
        SetWindowPos(source.Handle, HwndBottom, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private static IntPtr KeepAtBottom(IntPtr hwnd, int message, IntPtr wParam,
        IntPtr lParam, ref bool handled)
    {
        if (message != WmWindowPosChanging) return IntPtr.Zero;

        var position = Marshal.PtrToStructure<WindowPos>(lParam);
        position.HwndInsertAfter = HwndBottom;
        position.Flags &= ~SwpNoActivate;
        Marshal.StructureToPtr(position, lParam, fDeleteOld: false);
        return IntPtr.Zero;
    }

    /// <summary>
    /// Icons created from a bitmap own an unmanaged handle that GDI will not
    /// collect on its own - the tray icon is rebuilt on every refresh, so
    /// leaking one per reading adds up.
    /// </summary>
    public static void DestroyIconHandle(IntPtr handle)
    {
        if (handle != IntPtr.Zero) DestroyIcon(handle);
    }
}
