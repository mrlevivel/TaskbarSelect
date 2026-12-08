using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static class FocusTarget
{
    private const uint RestoreToMaximized = 2;
    private const uint RootAncestor = 2;
    private const uint NearestMonitor = 2;
    private const int RestoreWindow = 9;
    private const int SettleMilliseconds = 300;
    private const int GestureBudgetMilliseconds = 420;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;

        public bool HasArea { get { return Right > Left && Bottom > Top; } }

        public bool Near(Rect other)
        {
            return Math.Abs((long)Left - other.Left) <= 2 && Math.Abs((long)Top - other.Top) <= 2 &&
                Math.Abs((long)Right - other.Right) <= 2 && Math.Abs((long)Bottom - other.Bottom) <= 2;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public uint Length, Flags, ShowCommand;
        public Point MinimizedPosition, MaximizedPosition;
        public Rect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRectangle;
    }

    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(IntPtr window, [MarshalAs(UnmanagedType.Bool)] out bool current);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint id, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    internal struct Placement
    {
        public IntPtr Monitor;
        public Rect Normal, Screen;
        public bool Minimized, Maximized, RestoreMaximized;

        private bool SameLocation(Placement current)
        {
            return Monitor != IntPtr.Zero && Monitor == current.Monitor &&
                Normal.HasArea && current.Normal.HasArea && Normal.Near(current.Normal);
        }

        public bool CanRestoreFrom(Placement current)
        {
            return Minimized && current.Minimized && SameLocation(current) &&
                RestoreMaximized == current.RestoreMaximized;
        }

        public bool PreservedBy(Placement current)
        {
            if (current.Minimized || !SameLocation(current))
                return false;

            if (Minimized)
                return RestoreMaximized == current.Maximized && current.Screen.HasArea;

            return Maximized == current.Maximized && Screen.HasArea && current.Screen.HasArea && Screen.Near(current.Screen);
        }
    }

    private static bool TryReadPlacement(IntPtr target, out Placement result)
    {
        result = new Placement();
        var native = new WindowPlacement { Length = (uint)Marshal.SizeOf(typeof(WindowPlacement)) };
        if (!IsWindowVisible(target) || !GetWindowPlacement(target, ref native) || !native.NormalPosition.HasArea)
            return false;

        result.Minimized = IsIconic(target);
        result.Maximized = IsZoomed(target);
        result.RestoreMaximized = result.Maximized || (native.Flags & RestoreToMaximized) != 0;
        result.Normal = native.NormalPosition;
        result.Monitor = MonitorFromWindow(target, NearestMonitor);
        return result.Monitor != IntPtr.Zero &&
            (result.Minimized || (GetWindowRect(target, out result.Screen) && result.Screen.HasArea));
    }

    private static bool OnCurrentDesktop(IVirtualDesktopManager desktops, IntPtr target)
    {
        bool current;
        return desktops.IsWindowOnCurrentVirtualDesktop(target, out current) == 0 && current;
    }

    internal static bool KeyboardFocusVerified(IntPtr target)
    {
        var gui = new GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
        return GetForegroundWindow() == target && GetGUIThreadInfo(0, ref gui) &&
            gui.Focus != IntPtr.Zero && GetAncestor(gui.Focus, RootAncestor) == target &&
            GetForegroundWindow() == target;
    }

    internal static bool ForegroundStillRelated(IntPtr foreground, IntPtr original, IntPtr target, bool observingAction)
    {
        if (foreground == IntPtr.Zero)
            return observingAction;

        return foreground == original || foreground == target;
    }

    internal static bool RestoreForegroundMatches(IntPtr foreground, IntPtr target)
    {
        return target != IntPtr.Zero && foreground == target;
    }

    private static bool WaitFor(Func<long> now, Action pause, long deadline, Func<bool> context, Func<bool> observed)
    {
        while (now() < deadline && context())
        {
            if (observed())
                return true;

            pause();
        }

        return false;
    }

    internal static string ObserveInvokedCard(Func<bool> invokeCard, Func<bool> observe,
        Func<bool> focusedNormally, Func<long> now, Action pause, Func<bool> canRestore,
        Func<bool> restore, Func<bool> observeRecovery, Func<bool> focusedAfterRestore, Action<string> trace)
    {
        if (!invokeCard())
            return observe() ? "card-invoke-rejected" : "focus-context-changed";

        bool observationCanceled = false;
        long shellDeadline = Math.Min(now() + SettleMilliseconds, GestureBudgetMilliseconds);
        if (WaitFor(now, pause, shellDeadline, () =>
        {
            observationCanceled = observationCanceled || !observe();
            return !observationCanceled;
        }, focusedNormally))
            return "focused-in-place";

        if (observationCanceled || canRestore == null || !canRestore())
            return null;

        // Async dispatch can complete after this worker returns. Only observe
        // the outcome and never retry the request.
        long dispatchAt = now();
        if (dispatchAt >= GestureBudgetMilliseconds)
            return null;

        bool queued = restore();
        if (trace != null)
            trace(queued ? "minimized-restore-queued" : "minimized-restore-rejected");

        long recoveryDeadline = dispatchAt + SettleMilliseconds;
        if (queued && WaitFor(now, pause, recoveryDeadline, observeRecovery,
            () => focusedAfterRestore() && observeRecovery() && now() < recoveryDeadline))
        {
            if (trace != null)
                trace("minimized-restore-focused");
            return "focused-in-place";
        }

        if (queued && trace != null)
            trace("minimized-restore-unconfirmed");
        return null;
    }

    // Call once on a worker after the physical release has been validated.
    // The caller must revalidate the native card and user context at invocation.
    public static string Activate(IntPtr target, IntPtr originalForeground, Func<bool> identityStillValid,
        Func<bool> invokeCard, Func<bool> userContextStillValid)
    {
        return Activate(target, originalForeground, identityStillValid, invokeCard, userContextStillValid, null, null);
    }

    public static string Activate(IntPtr target, IntPtr originalForeground, Func<bool> identityStillValid,
        Func<bool> invokeCard, Func<bool> userContextStillValid, Func<bool> recoveryContext, Action<string> trace,
        Func<IntPtr, bool> isShellTransition = null)
    {
        if (target == IntPtr.Zero || originalForeground == IntPtr.Zero ||
            identityStillValid == null || userContextStillValid == null)
            return "focus-context-changed";

        var age = Stopwatch.StartNew();
        Func<long> now = () => age.ElapsedMilliseconds;
        Action pause = () => Thread.Sleep(8);
        Func<IntPtr, bool, bool> foregroundRelated = (foreground, observing) =>
            ForegroundStillRelated(foreground, originalForeground, target, observing) ||
            (observing && isShellTransition != null && isShellTransition(foreground));
        Func<bool, bool> guarded = observing => userContextStillValid() && identityStillValid() &&
            foregroundRelated(GetForegroundWindow(), observing);
        Func<bool> canAct = () => now() < GestureBudgetMilliseconds && guarded(false);

        if (!canAct() || GetAncestor(target, RootAncestor) != target)
            return "focus-context-changed";

        IVirtualDesktopManager desktops = null;
        try
        {
            var desktopClass = Type.GetTypeFromCLSID(new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a"));
            desktops = (IVirtualDesktopManager)Activator.CreateInstance(desktopClass);
            if (!OnCurrentDesktop(desktops, target))
                return "focus-desktop-unverified";

            Placement saved;
            if (!TryReadPlacement(target, out saved))
                return "focus-placement-unverified";

            Func<bool> observe = () => now() < GestureBudgetMilliseconds && guarded(true);
            Func<bool> samePlacement = () =>
            {
                Placement current;
                return TryReadPlacement(target, out current) && saved.PreservedBy(current);
            };
            Func<bool> focused = () => KeyboardFocusVerified(target) && samePlacement() &&
                OnCurrentDesktop(desktops, target);
            Func<bool> focusedNormally = () => focused() && observe() && GetForegroundWindow() == target;

            if (focusedNormally())
                return "already-focused-in-place";

            if (invokeCard == null)
                return "card-invoke-unavailable";

            if (!OnCurrentDesktop(desktops, target) || !canAct())
                return "focus-context-changed";

            IntPtr foreground = GetForegroundWindow();
            if (foreground == target)
                return WaitFor(now, pause, Math.Min(now() + SettleMilliseconds, GestureBudgetMilliseconds),
                    observe, focusedNormally) ? "focused-in-place" : "focus-unconfirmed";

            if (foreground != originalForeground)
                return "focus-context-changed";

            Func<bool> recoveryAllowed = () => recoveryContext != null &&
                RestoreForegroundMatches(GetForegroundWindow(), target) && OnCurrentDesktop(desktops, target) &&
                guarded(false) && recoveryContext() && GetAncestor(target, RootAncestor) == target &&
                GetForegroundWindow() == target;
            Func<bool> canRestore = () =>
            {
                Placement current;
                return saved.Minimized && recoveryAllowed() && TryReadPlacement(target, out current) &&
                    saved.CanRestoreFrom(current) && recoveryAllowed() && IsIconic(target) &&
                    GetForegroundWindow() == target;
            };
            string invokedResult = ObserveInvokedCard(invokeCard, observe, focusedNormally, now, pause, canRestore,
                () => ShowWindowAsync(target, RestoreWindow), recoveryAllowed, focused, trace);
            if (invokedResult != null)
                return invokedResult;

            if (!userContextStillValid())
                return "focus-context-changed";

            foreground = GetForegroundWindow();
            if (!foregroundRelated(foreground, true))
                return "invoked-different-foreground";
            if (foreground == target && identityStillValid() && KeyboardFocusVerified(target) && !samePlacement())
                return "focus-placement-unverified";
            return "focus-unconfirmed";
        }
        catch (COMException)
        {
            return "focus-desktop-unverified";
        }
        finally
        {
            if (desktops != null)
                Marshal.ReleaseComObject(desktops);
        }
    }
}
