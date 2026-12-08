using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal interface IShelfPeekSurface : IDisposable
    {
        IntPtr Handle { get; }
        bool Visible { get; }
        bool Create(Rectangle bounds, IntPtr anchorWindow);
        bool Resize(Rectangle bounds);
        bool EnableClickThrough();
        bool ShowBehind(IntPtr anchorWindow);
        bool TryFreeze();
        void Hide(IntPtr outline);
    }

    // Begin non-layered for DWM setup, then enable layered input passthrough before display.
    // The source HWND is never moved or shown.
    internal sealed class ShelfPeekSurface : NativeWindow, IShelfPeekSurface
    {
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int count);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr window, IntPtr after, int x, int y,
            int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr batch);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
        Rectangle bounds;
        bool clickThroughReady;
        NativeWindow snapshot;
        internal static int WindowStyle { get { return unchecked((int)0x80000000) | 0x08000000; } } // WS_POPUP | WS_DISABLED
        internal static int ExtendedStyle { get { return 0x8 | 0x80 | 0x20 | 0x08000000; } } // TOPMOST | TOOLWINDOW | TRANSPARENT | NOACTIVATE
        internal static int PresentedExtendedStyle { get { return ExtendedStyle | 0x80000; } } // plus WS_EX_LAYERED
        public bool Visible { get { return Handle != IntPtr.Zero && IsWindowVisible(Handle); } }
        internal bool Frozen { get { return snapshot != null && IsWindowVisible(snapshot.Handle); } }
        internal bool OwnsWindow(IntPtr window)
        { return window != IntPtr.Zero && (window == Handle || (snapshot != null && window == snapshot.Handle)); }

        public bool Create(Rectangle requested, IntPtr anchorWindow)
        {
            if (Handle != IntPtr.Zero || !IsWindow(anchorWindow)) return false;
            bounds = requested;
            var parameters = new CreateParams { Caption = "Taskbar Select hover preview", Style = WindowStyle, ExStyle = ExtendedStyle,
                X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height };
            CreateHandle(parameters);
            if (Handle == IntPtr.Zero || !ShelfPreviewGlass.Configure(Handle, true)) return false;
            ShelfPreviewGlass.DisableNativeTransitions(Handle);
            return true;
        }

        public bool Resize(Rectangle requested)
        {
            bounds = requested;
            return Handle != IntPtr.Zero && SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                0x4 | 0x10 | 0x200); // NOZORDER | NOACTIVATE | NOOWNERZORDER
        }

        public bool EnableClickThrough()
        {
            if (Handle == IntPtr.Zero || Visible || clickThroughReady) return false;
            int style = GetWindowLong(Handle, -20);
            if ((style & PresentedExtendedStyle) != ExtendedStyle ||
                SetWindowLong(Handle, -20, style | 0x80000) == 0 ||
                (GetWindowLong(Handle, -20) & PresentedExtendedStyle) != PresentedExtendedStyle) return false;
            clickThroughReady = SetLayeredWindowAttributes(Handle, 0, 255, 2); // LWA_ALPHA
            return clickThroughReady;
        }

        public bool ShowBehind(IntPtr anchorWindow)
        {
            if (!clickThroughReady || Handle == IntPtr.Zero || !IsWindow(anchorWindow) ||
                (GetWindowLong(Handle, -20) & PresentedExtendedStyle) != PresentedExtendedStyle) return false;
            if (!SetWindowPos(Handle, anchorWindow, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x10 | 0x200)) return false;
            ShowWindow(Handle, 8); // SW_SHOWNA, on the overlay only
            return Visible && IsWindow(anchorWindow) && SetWindowPos(Handle, anchorWindow, bounds.X, bounds.Y,
                bounds.Width, bounds.Height, 0x10 | 0x200);
        }

        public bool TryFreeze()
        {
            if (!Visible || !clickThroughReady || snapshot != null || (long)bounds.Width * bounds.Height > 16777216L) return false;
            var next = new NativeWindow();
            try {
                using (var pixels = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb)) {
                    // Ask Windows to print our own preview popup. No screen DC
                    // or source application window is read by this capture.
                    var sentinel = Color.FromArgb(241, 5, 201);
                    using (var graphics = Graphics.FromImage(pixels)) {
                        graphics.Clear(sentinel);
                        IntPtr dc = graphics.GetHdc();
                        try { if (!PrintWindow(Handle, dc, 2)) return false; } // PW_RENDERFULLCONTENT
                        finally { graphics.ReleaseHdc(dc); }
                    }
                    if (!HasSnapshotPixels(pixels, sentinel)) return false;
                    next.CreateHandle(new CreateParams { Caption = "Taskbar Select hover handoff", Style = WindowStyle,
                        ExStyle = PresentedExtendedStyle, X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height });
                    if (next.Handle == IntPtr.Zero) return false;
                    ShelfPreviewGlass.DisableNativeTransitions(next.Handle);
                    if (!ShelfPaint.PresentLayered(next.Handle, pixels, bounds.Location)) return false;
                }
                IntPtr abovePreview = GetWindow(Handle, 3); // GW_HWNDPREV
                if (abovePreview == IntPtr.Zero || (GetWindowLong(abovePreview, -20) & 0x8) == 0) abovePreview = new IntPtr(-1); // HWND_TOPMOST
                if (!SetWindowPos(next.Handle, abovePreview, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    0x10 | 0x40 | 0x200) || !IsWindowVisible(next.Handle) || DwmFlush() != 0) return false;
                snapshot = next;
                return true;
            } catch (Exception) { return false; }
            finally { if (snapshot != next && next.Handle != IntPtr.Zero) next.DestroyHandle(); }
        }

        static bool HasSnapshotPixels(Bitmap pixels, Color sentinel)
        {
            bool hasContent = false;
            for (int row = 1; row <= 3; row++) {
                for (int column = 1; column <= 3; column++) {
                    Color sample = pixels.GetPixel(pixels.Width * column / 4, pixels.Height * row / 4);
                    if (sample.A != 255 || sample.ToArgb() == sentinel.ToArgb()) return false;
                    hasContent |= (sample.ToArgb() & 0xffffff) != 0;
                }
            }
            return hasContent;
        }

        public void Hide(IntPtr outline)
        {
            var frozen = snapshot == null ? IntPtr.Zero : snapshot.Handle;
            var batch = BeginDeferWindowPos(3);
            batch = HideInBatch(batch, Handle);
            batch = HideInBatch(batch, outline);
            batch = HideInBatch(batch, frozen);
            if (batch != IntPtr.Zero && EndDeferWindowPos(batch)) return;
            if (Visible) ShowWindow(Handle, 0);
            if (outline != IntPtr.Zero && IsWindowVisible(outline)) ShowWindow(outline, 0);
            if (frozen != IntPtr.Zero && IsWindowVisible(frozen)) ShowWindow(frozen, 0);
        }

        static IntPtr HideInBatch(IntPtr batch, IntPtr window)
        {
            const uint hideOnly = 0x80 | 0x200 | 0x10 | 4 | 2 | 1; // HIDEWINDOW and no activation, owner reorder, move or resize
            return batch == IntPtr.Zero || window == IntPtr.Zero || !IsWindowVisible(window) ? batch :
                DeferWindowPos(batch, window, IntPtr.Zero, 0, 0, 0, 0, hideOnly);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0084) { message.Result = new IntPtr(-1); return; } // HTTRANSPARENT
            if (message.Msg == 0x0021) { message.Result = new IntPtr(4); return; } // MA_NOACTIVATEANDEAT
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            clickThroughReady = false;
            var frozen = snapshot; snapshot = null;
            try { if (frozen != null && frozen.Handle != IntPtr.Zero) frozen.DestroyHandle(); }
            finally { if (Handle != IntPtr.Zero) DestroyHandle(); }
        }
    }

    internal sealed class ShelfPeek : IDisposable, IFocusIndicatorHandoff
    {
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        readonly Func<ShelfWindow, bool> validate;
        readonly IShelfThumbnailApi api;
        readonly Func<IntPtr, bool> sourceVisible;
        readonly Func<IntPtr, bool> sourceIconic;
        readonly Func<Rectangle, bool> boundsAllowed;
        readonly Func<IShelfPeekSurface> createSurface;
        readonly bool automaticRefresh, previewMinimized;
        readonly Timer refresh = new Timer { Interval = 250 };
        IShelfPeekSurface surface;
        FocusIndicatorSurface previewFrame;
        IntPtr thumbnail;
        Size sourceSize;
        ShelfWindow source;
        ShelfFocusHandoff focusHandoff;
        string handoffDevice;
        Rectangle requestedBounds, thumbnailBounds;
        Rectangle shownBounds;
        bool disposed, sourceWasMinimized, clippedPreview;
        static readonly string focusTracePath = Environment.GetEnvironmentVariable("TASKBARSELECT_GHOST_FOCUS_QA_TRACE");
        StringBuilder focusTrace;
        Stopwatch focusTraceClock;

        internal ShelfPeek(Func<ShelfWindow, bool> validate, IShelfThumbnailApi api = null, bool previewMinimized = false)
            : this(validate, api ?? new ShelfRecoveryThumbnailApi(), Native.IsWindowVisible,
                IsIconic, InSingleMonitor, delegate { return new ShelfPeekSurface(); }, true, previewMinimized) { }

        // Pure tests inject visibility, work-area and destination behavior; production always uses native checks.
        internal ShelfPeek(Func<ShelfWindow, bool> validate, IShelfThumbnailApi api, Func<IntPtr, bool> sourceVisible,
            Func<Rectangle, bool> boundsAllowed, Func<IShelfPeekSurface> createSurface)
            : this(validate, api, sourceVisible, delegate { return false; }, boundsAllowed, createSurface, false) { }

        internal ShelfPeek(Func<ShelfWindow, bool> validate, IShelfThumbnailApi api, Func<IntPtr, bool> sourceVisible,
            Func<IntPtr, bool> sourceIconic, Func<Rectangle, bool> boundsAllowed, Func<IShelfPeekSurface> createSurface,
            bool previewMinimized = false)
            : this(validate, api, sourceVisible, sourceIconic, boundsAllowed, createSurface, false, previewMinimized) { }

        ShelfPeek(Func<ShelfWindow, bool> validate, IShelfThumbnailApi api, Func<IntPtr, bool> sourceVisible,
            Func<IntPtr, bool> sourceIconic, Func<Rectangle, bool> boundsAllowed,
            Func<IShelfPeekSurface> createSurface, bool automaticRefresh, bool previewMinimized = false)
        {
            if (validate == null || api == null || sourceVisible == null || sourceIconic == null || boundsAllowed == null || createSurface == null)
                throw new ArgumentNullException();
            this.validate = validate; this.api = api; this.sourceVisible = sourceVisible; this.sourceIconic = sourceIconic;
            this.boundsAllowed = boundsAllowed; this.createSurface = createSurface; this.automaticRefresh = automaticRefresh;
            this.previewMinimized = previewMinimized;
            refresh.Tick += delegate { Check(); };
        }

        static bool InSingleMonitor(Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;
            bool found = false, failed = false;
            bool enumerated = Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                delegate(IntPtr monitor, IntPtr dc, ref Native.Rect unused, IntPtr data) {
                    var info = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
                    if (!Native.GetMonitorInfo(monitor, ref info)) failed = true;
                    else if (Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom).Contains(bounds)) found = true;
                    return true;
                }, IntPtr.Zero);
            return enumerated && !failed && found;
        }

        bool Valid(ShelfWindow candidate)
        {
            try { return !disposed && WindowShelfPolicy.SameWindow(candidate, candidate) &&
                (previewMinimized || !sourceWasMinimized) && SourceStateCurrent(candidate.Handle) &&
                validate(candidate) && SourceStateCurrent(candidate.Handle); }
            catch (Exception) { return false; }
        }

        bool SourceStateCurrent(IntPtr window)
        { return sourceVisible(window) && sourceIconic(window) == sourceWasMinimized; }

        internal bool IsVisible { get { return source != null && surface != null && surface.Visible; } }
        internal IntPtr SourceHandle { get { return IsVisible ? source.Handle : IntPtr.Zero; } }
        internal IntPtr WindowHandle { get { return IsVisible ? surface.Handle : IntPtr.Zero; } }
        internal bool HoldingForFocus { get { return focusHandoff != null; } }
        internal bool HasPreviewFrame
        { get { return previewFrame != null && previewFrame.Uploaded && Native.IsWindowVisible(previewFrame.Handle); } }
        internal IntPtr PreviewFrameHandle { get { return HasPreviewFrame ? previewFrame.Handle : IntPtr.Zero; } }
        internal bool HasFrozenImage { get; private set; }
        internal bool FocusHandoffReady { get { return focusHandoff != null && focusHandoff.Ready; } }
        internal string FocusHandoffObservationFailure { get { return focusHandoff == null ? null : focusHandoff.ObservationFailure; } }
        internal double? FocusHandoffEnergyPhase { get; private set; }
        internal bool IsPreviewing(ShelfWindow window)
        { return IsVisible && WindowShelfPolicy.SameWindow(source, window); }

        internal bool OwnsWindow(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            var host = surface as ShelfPeekSurface;
            return (host != null && host.OwnsWindow(window)) || (previewFrame != null && window == previewFrame.Handle);
        }

        internal bool BeginFocusHandoff(ShelfWindow window, IntPtr foreground, long now,
            Func<IntPtr, bool> transientForeground = null)
        {
            if (focusHandoff != null || !IsPreviewing(window) || !Valid(source)) return false;
            handoffDevice = ShelfPreviewAction.ReadLocationSourceDevice(source);
            if (String.IsNullOrEmpty(handoffDevice)) return false;
            focusHandoff = new ShelfFocusHandoff(foreground, source.Handle, now, sourceWasMinimized, transientForeground);
            var outline = previewFrame;
            FocusHandoffEnergyPhase = HasPreviewFrame && FocusIndicatorSurface.MarksFocusSurface(outline.Handle, surface.Handle)
                ? (double?)ReadPreviewEnergyPhase(outline) : null;
            if (transientForeground != null && FocusHandoffEnergyPhase.HasValue) outline.HoldPreviewPixels();
            // The frozen body goes above the DWM host and below the outline.
            // Animation may repaint the outline, but must not stack it back
            // immediately above the DWM host while the frozen body is there.
            if (outline != null) outline.HoldPreviewStack(true);
            HasFrozenImage = surface.TryFreeze();
            if (!HasFrozenImage && outline != null) outline.HoldPreviewStack(false);
            if (AppProfile.IsTest && !String.IsNullOrEmpty(focusTracePath)) {
                focusTrace = new StringBuilder(); focusTraceClock = Stopwatch.StartNew();
                TraceHandoff("start iconic=" + sourceWasMinimized + " frozen=" + HasFrozenImage + " preview-size=" + shownBounds.Size);
            }
            // The registration remains live. A restore can change its iconic
            // state or source dimensions before the real window is composed.
            refresh.Stop();
            return true;
        }

        internal bool KeepFocusHandoff(IntPtr foreground, long now)
        {
            if (focusHandoff == null) return false;
            focusHandoff.StartObservation();
            if (!IsVisible) return RejectHandoffObservation("preview");
            if (!FocusIndicatorNative.DesktopAllowed()) return RejectHandoffObservation("desktop");
            if (!focusHandoff.AllowsForeground(foreground)) return RejectHandoffObservation("foreground");
            if (!boundsAllowed(requestedBounds)) return RejectHandoffObservation("monitor-layout");
            uint process;
            bool visible = sourceVisible(source.Handle);
            if (!visible && !focusHandoff.MayBeRestoringHidden(now)) return RejectHandoffObservation("source-hidden");
            if (Native.GetWindowThreadProcessId(source.Handle, out process) == 0 ||
                process != source.Process || NativeProcessIdentity.Started(process) != source.ProcessStarted)
                return RejectHandoffObservation("source-identity");
            if (!focusHandoff.AllowsSourceMonitor(handoffDevice, ShelfPreviewAction.ReadLocationSourceDevice(source), now))
                return RejectHandoffObservation("source-monitor");
            Rectangle frame = Rectangle.Empty;
            Native.Rect native;
            if (foreground == source.Handle && visible && !sourceIconic(source.Handle) &&
                Native.DwmGetWindowAttribute(source.Handle, 9, out native, Marshal.SizeOf(typeof(Native.Rect))) == 0 &&
                native.Right > native.Left && native.Bottom > native.Top)
                frame = Rectangle.FromLTRB(native.Left, native.Top, native.Right, native.Bottom);
            bool keep = focusHandoff.Keep(foreground, frame, now);
            if (FocusHandoffObservationFailure != null) TraceHandoff("cancel " + FocusHandoffObservationFailure);
            if (focusTrace != null) TraceHandoff("observation visible=" + visible + " focused=" + (foreground == source.Handle) +
                " native-frame=" + (!frame.IsEmpty) + " ready=" + focusHandoff.Ready + " keep=" + keep + (frame.IsEmpty ? "" :
                " delta(left,top,width,height)=" + (frame.Left - shownBounds.Left) + "," + (frame.Top - shownBounds.Top) + "," +
                (frame.Width - shownBounds.Width) + "," + (frame.Height - shownBounds.Height)));
            return keep;
        }

        bool RejectHandoffObservation(string reason)
        {
            TraceHandoff("cancel " + reason);
            return focusHandoff.RejectObservation(reason);
        }

        void TraceHandoff(string stage)
        {
            if (focusTrace != null) focusTrace.Append(focusTraceClock.ElapsedMilliseconds).Append("ms ").AppendLine(stage);
        }

        void WriteHandoffTrace()
        {
            if (focusTrace == null) return;
            TraceHandoff("remove preview");
            string entry = focusTrace.ToString(); focusTrace = null; focusTraceClock = null;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                try { System.IO.File.AppendAllText(focusTracePath, entry + Environment.NewLine); }
                catch (System.IO.IOException) { }
                catch (UnauthorizedAccessException) { }
            });
        }

        bool IFocusIndicatorHandoff.Ready { get { return FocusHandoffReady; } }

        double? IFocusIndicatorHandoff.PhaseFor(FocusedWindowSnapshot target)
        {
            return OwnsPreviewFrameFor(target) ? (double?)ReadPreviewEnergyPhase(previewFrame) : null;
        }

        static double ReadPreviewEnergyPhase(FocusIndicatorSurface frame)
        {
            double phase = frame.EnergyPhase;
            return Double.IsNaN(phase) ? 0 : Math.Max(0, Math.Min(1, phase));
        }

        bool OwnsPreviewFrameFor(FocusedWindowSnapshot target)
        {
            var frame = previewFrame;
            return focusHandoff != null && IsVisible && target != null && target.Window == source.Handle &&
                target.Process == source.Process && WindowStatePolicy.WorkerStarted(target) == source.ProcessStarted &&
                frame != null && frame.Uploaded && Native.IsWindowVisible(frame.Handle) &&
                FocusIndicatorSurface.MarksFocusSurface(frame.Handle, surface.Handle);
        }

        FocusIndicatorSurface IFocusIndicatorHandoff.Adopt(FocusIndicatorVisual next, Action<IFocusIndicatorSurface, Exception> stopped)
        {
            if (!FocusHandoffReady || next == null || !OwnsPreviewFrameFor(next.Target.Identity)) return null;
            var frame = previewFrame;
            if (!frame.TryAdoptPreview(next, stopped, allowGeometryChange: clippedPreview)) {
                TraceHandoff("frame adoption unavailable"); return null;
            }
            previewFrame = null;
            TraceHandoff("frame retained and recolored");
            return frame;
        }

        internal static Color ComplementaryBorder(string preset)
        { return OppositeHue(FocusAppearance.Accent(preset, true)); }

        static Color OppositeHue(Color accent)
        {
            // Reflect RGB around its channel midpoint to rotate hue by 180°,
            // preserving saturation and lightness of the bright palette accent.
            int minimum = Math.Min(accent.R, Math.Min(accent.G, accent.B));
            int maximum = Math.Max(accent.R, Math.Max(accent.G, accent.B));
            int sum = minimum + maximum;
            return Color.FromArgb(sum - accent.R, sum - accent.G, sum - accent.B);
        }

        internal static FocusIndicatorVisual CreatePreviewFrame(FocusIndicatorTarget target, Settings settings, bool dark, bool allowLighting)
        {
            if (settings == null) return null;
            return ColorPreviewFrame(CreateNormalFrame(target, settings, dark, allowLighting), settings.AccentPreset);
        }

        static FocusIndicatorVisual CreateNormalFrame(FocusIndicatorTarget target, Settings settings, bool dark, bool allowLighting)
        {
            var lighting = allowLighting ? FocusAppearance.ResolveLighting(settings.FocusIndicatorLighting, settings.FocusIndicatorGlow) :
                FocusLightingMode.None;
            return FocusIndicatorVisual.Create(target, FocusAppearance.FrameStyle(settings.FocusIndicatorStyle), settings.AccentPreset, dark, false,
                (int)lighting, settings.FocusIndicatorFinish);
        }

        static FocusIndicatorVisual ColorPreviewFrame(FocusIndicatorVisual visual, string preset)
        {
            if (visual == null) return null;
            var accent = ComplementaryBorder(preset);
            visual.AccentColor = accent;
            if (!visual.GlowColor.IsEmpty) visual.GlowColor = Color.FromArgb(visual.GlowColor.A, accent);
            if (visual.Finish == FocusFrameFinish.AccentOutline) visual.Outer = visual.Inner = accent;
            else visual.Inner = OppositeHue(visual.Inner);
            return visual;
        }

        internal void UpdatePreviewFrame(Settings settings, IntPtr anchorWindow, Rectangle frameClip = default(Rectangle))
        {
            if (settings == null || FocusAppearance.FrameStyle(settings.FocusIndicatorStyle) == FocusIndicatorMode.Off) {
                var ownedFrame = previewFrame;
                previewFrame = null;
                FocusHandoffEnergyPhase = null;
                if (ownedFrame != null) ownedFrame.Dispose();
                return;
            }
            if (!IsVisible || previewFrame != null || HoldingForFocus) return;
            FocusIndicatorSurface frame = null;
            try {
                var host = surface;
                var foreground = FocusedWindowNative.Foreground();
                if (!FocusIndicatorNative.DesktopAllowed() || !Native.IsWindow(anchorWindow)) return;
                var target = FocusIndicatorNative.Read(host.Handle);
                if (target == null) return;
                // The thumbnail host has no native frame, so its own corner
                // preference says nothing about the window drawn inside it.
                target.Corner = FocusIndicatorNative.ReadCornerRadius(source.Handle, target.Dpi);
                if (!frameClip.IsEmpty) target.Monitors = new[] { frameClip };
                var visual = CreatePreviewFrame(target, settings, FocusIndicatorNative.Dark(), FocusIndicatorNative.GlowAllowed());
                if (visual == null) return;
                // The only target is our nonactivating DWM preview popup. The
                // actual app window may be covered, elevated, or minimized.
                frame = new FocusIndicatorSurface(stopped: delegate(IFocusIndicatorSurface window, Exception failure) {
                    if (focusTrace != null) TraceHandoff("preview frame stopped: " + (failure == null ? "ownership changed" : failure.GetType().Name));
                }, current: delegate {
                    var currentForeground = FocusedWindowNative.Foreground();
                    bool current = !disposed && Object.ReferenceEquals(surface, host) && host.Visible &&
                        (Native.IsWindow(anchorWindow) || (clippedPreview && focusHandoff != null)) &&
                        FocusIndicatorNative.DesktopAllowed() &&
                        (focusHandoff == null ? currentForeground == foreground : focusHandoff.AllowsForeground(currentForeground));
                    if (!current && focusTrace != null) TraceHandoff("preview guard: host=" + host.Visible +
                        " desktop=" + FocusIndicatorNative.DesktopAllowed() + " foreground=" + currentForeground);
                    return current;
                }, ownedPreview: host.Handle);
                frame.Present(visual);
                previewFrame = frame;
            } catch (Exception) {
                if (frame != null) frame.Dispose();
            }
        }

        internal bool Show(ShelfWindow candidate, Rectangle bounds, IntPtr anchorWindow, Settings frameSettings = null,
            Rectangle frameClip = default(Rectangle))
        {
            Hide();
            try {
                if (disposed || anchorWindow == IntPtr.Zero || bounds.Width <= 0 || bounds.Height <= 0 ||
                    !boundsAllowed(bounds) || !WindowShelfPolicy.SameWindow(candidate, candidate)) return false;
                sourceWasMinimized = sourceIconic(candidate.Handle);
                if (!Valid(candidate)) return false;
                surface = createSurface();
                if (surface == null || !surface.Create(bounds, anchorWindow)) return Fail();
                if (api.Register(surface.Handle, candidate.Handle, out thumbnail) != 0 || thumbnail == IntPtr.Zero ||
                    !Valid(candidate) || api.Query(thumbnail, out sourceSize) != 0 || !Valid(candidate)) return Fail();
                Rectangle fitted = ShelfPreviewLayout.AspectFit(sourceSize, new Rectangle(Point.Empty, bounds.Size));
                Rectangle surfaceFit = fitted;
                surfaceFit.Offset(bounds.Location);
                var destination = new Rectangle(Point.Empty, fitted.Size);
                if (fitted.IsEmpty || !bounds.Contains(surfaceFit) || api.Update(thumbnail, fitted, 255) != 0 ||
                    !Valid(candidate) || !surface.Resize(surfaceFit) ||
                    api.Update(thumbnail, destination, 255) != 0 ||
                    !Valid(candidate) || !surface.EnableClickThrough() || !Valid(candidate) ||
                    !surface.ShowBehind(anchorWindow) || !Valid(candidate)) return Fail();
                source = candidate; requestedBounds = bounds; thumbnailBounds = destination; shownBounds = surfaceFit;
                clippedPreview = !frameClip.IsEmpty;
                UpdatePreviewFrame(frameSettings, anchorWindow, frameClip);
                if (automaticRefresh) refresh.Start();
                return true;
            } catch (Exception) { return Fail(); }
        }

        bool Fail() { Hide(); return false; }

        internal void Check()
        {
            if (focusHandoff != null) return;
            if (!IsVisible) { Hide(); return; }
            try {
                Size current;
                if (!boundsAllowed(requestedBounds) || !Valid(source) || thumbnail == IntPtr.Zero ||
                    api.Query(thumbnail, out current) != 0 || current != sourceSize || !Valid(source) ||
                    api.Update(thumbnail, thumbnailBounds, 255) != 0 || !Valid(source)) Hide();
            } catch (Exception) { Hide(); }
        }

        internal void Hide()
        {
            WriteHandoffTrace();
            if (!disposed) refresh.Stop();
            source = null; requestedBounds = thumbnailBounds = shownBounds = Rectangle.Empty; sourceSize = Size.Empty;
            sourceWasMinimized = clippedPreview = false;
            HasFrozenImage = false;
            focusHandoff = null; handoffDevice = null;
            FocusHandoffEnergyPhase = null;
            IntPtr ownedThumbnail = thumbnail; thumbnail = IntPtr.Zero;
            var ownedSurface = surface; surface = null;
            var ownedFrame = previewFrame; previewFrame = null;
            // The popup must stop covering the live window while its DWM
            // thumbnail is still intact. Unregistering first exposes its backing.
            try { if (ownedSurface != null) ownedSurface.Hide(ownedFrame == null ? IntPtr.Zero : ownedFrame.Handle); }
            catch (Exception) { }
            try { if (ownedFrame != null) ownedFrame.Dispose(); }
            catch (Exception) { }
            try { if (ownedSurface != null) ownedSurface.Dispose(); }
            catch (Exception) { }
            try { if (ownedThumbnail != IntPtr.Zero) api.Unregister(ownedThumbnail); }
            catch (Exception) { }
        }

        public void Dispose()
        {
            if (disposed) return;
            Hide(); disposed = true; refresh.Dispose();
        }
    }
}
