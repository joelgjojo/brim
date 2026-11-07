using System.Runtime.InteropServices;
using static Brim.Native;

namespace Brim;

/// Global low-level mouse hook: swallows edge clicks (and freezes the pointer while sliding)
/// so apps never see them. Runs on the UI thread, which must keep pumping messages.
/// Windows removes hooks that take too long, so every path here is quick and never throws.
sealed class MouseHook : IDisposable
{
    private readonly GestureEngine engine;
    private readonly LowLevelMouseProc proc; // keep a reference so the GC doesn't collect the delegate
    private IntPtr hook;

    public MouseHook(GestureEngine engine)
    {
        this.engine = engine;
        proc = Callback;
        hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) Log.Write($"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
    }

    public bool IsInstalled => hook != IntPtr.Zero;

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if ((info.flags & LLMHF_INJECTED) == 0) // ignore synthetic input from other tools
                {
                    bool swallow = (int)wParam switch
                    {
                        WM_LBUTTONDOWN => engine.MouseDown(),
                        WM_LBUTTONUP => engine.MouseUp(),
                        WM_MOUSEMOVE => engine.IsSliding, // freeze the pointer while sliding
                        _ => false,
                    };
                    if (swallow) return (IntPtr)1;
                }
            }
        }
        catch (Exception e) { Log.Write("mouse hook: " + e.Message); }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
    }
}
