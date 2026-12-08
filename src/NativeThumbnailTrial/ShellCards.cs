using System;
using System.Runtime.InteropServices;
using System.Windows;

internal sealed class PreviewCard
{
    public readonly Rect Outer;
    public readonly Rect Body;
    public readonly string Caption;
    public readonly bool CanInvoke;
    internal readonly ShellCards.PopupContext Context;

    internal PreviewCard(Rect outer, Rect body, string caption, ShellCards.PopupContext context, bool canInvoke = true)
    {
        Outer = outer;
        Body = body;
        Caption = caption;
        Context = context;
        CanInvoke = canInvoke;
    }
}

internal static class ShellCards
{
    private const string Library = "MultiAppPopupCache.dll";
    private const int CaptionWidth = 1024;
    private const int MaxCards = 128;
    private const int RectSize = 16;
    private const int InvokeOffset = 2 * RectSize;
    private const int CaptionOffset = InvokeOffset + sizeof(int);
    private const int CardSize = CaptionOffset + CaptionWidth * 2;
    private static readonly PreviewCard[] Empty = new PreviewCard[0];

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left, Top, Right, Bottom;

        internal static NativeRect From(Rect bounds)
        {
            return new NativeRect {
                Left = (int)bounds.Left, Top = (int)bounds.Top,
                Right = (int)bounds.Right, Bottom = (int)bounds.Bottom
            };
        }

        internal Rect ToRect()
        {
            return new Rect(Left, Top, (double)Right - Left, (double)Bottom - Top);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PopupContext
    {
        internal IntPtr Site;
        internal NativeRect Bounds;
        internal uint Owner;
        internal uint Dpi;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool InvokeGuard();

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    private static extern int ReadMultiAppCards(IntPtr popup, out IntPtr cards, out PopupContext context);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    private static extern void FreeMultiAppCards(IntPtr cards);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvokeMultiAppCard(IntPtr popup, ref PopupContext context,
        ref NativeRect outer, ref NativeRect body, string caption, InvokeGuard guard);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    private static extern void CloseMultiAppPopupCache();

    internal static void VerifyReaderAvailable()
    {
        // No COM cache exists on the UI thread. Resolve the bundled DLL before taking any input hooks.
        CloseMultiAppPopupCache();
    }

    public static PreviewCard[] Read(IntPtr popup)
    {
        IntPtr cards;
        PopupContext context;
        int count = ReadMultiAppCards(popup, out cards, out context);
        if (cards == IntPtr.Zero) return Empty;
        try
        {
            if (count < 1 || count > MaxCards) return Empty;
            var result = new PreviewCard[count];
            for (int i = 0; i < count; i++)
            {
                IntPtr address = IntPtr.Add(cards, i * CardSize);
                var outer = (NativeRect)Marshal.PtrToStructure(address, typeof(NativeRect));
                var body = (NativeRect)Marshal.PtrToStructure(IntPtr.Add(address, RectSize), typeof(NativeRect));
                var caption = Marshal.PtrToStringUni(IntPtr.Add(address, CaptionOffset));
                bool canInvoke = Marshal.ReadInt32(address, InvokeOffset) != 0;
                result[i] = new PreviewCard(outer.ToRect(), body.ToRect(), caption, context, canInvoke);
            }
            return result;
        }
        finally
        {
            FreeMultiAppCards(cards);
        }
    }

    public static bool Invoke(IntPtr popup, PreviewCard expected)
    {
        return Invoke(popup, expected, null);
    }

    public static bool Invoke(IntPtr popup, PreviewCard expected, Func<bool> stillCurrent)
    {
        if (expected == null || !expected.CanInvoke) return false;
        var context = expected.Context;
        var outer = NativeRect.From(expected.Outer);
        var body = NativeRect.From(expected.Body);
        InvokeGuard guard = stillCurrent == null ? null : (InvokeGuard)delegate
        {
            try { return stillCurrent(); }
            catch (Exception) { return false; }
        };
        return InvokeMultiAppCard(popup, ref context, ref outer, ref body, expected.Caption, guard);
    }

    // The cache and COM reference belong to the calling MTA worker.
    public static void CloseThreadCache()
    {
        CloseMultiAppPopupCache();
    }
}
