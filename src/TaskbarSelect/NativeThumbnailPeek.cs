using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TaskbarSelect
{
    internal sealed class NativeThumbnailPeek : IDisposable, IFocusIndicatorHandoff
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

        readonly PreviewTester reader;
        readonly ShelfPeek peek;
        readonly ShelfPeekDwell dwell = new ShelfPeekDwell();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Func<ShelfWindow, bool> allowed;
        readonly string tracePath = AppProfile.IsTest ? Environment.GetEnvironmentVariable("TASKBARSELECT_NATIVE_FRAME_TRACE") : null;
        readonly object traceGate = new object();
        PreviewTester.HoverSnapshot hover, dismissedHover;
        PreviewTester.FocusRequest handoff;
        double? handoffPhase;
        bool frameAdopted;
        ShelfWindow source;
        IntPtr hoverForeground;
        long acknowledged, handoffStarted, hoverInteraction, nextAttemptAt;
        Rectangle frameClip, previewBounds;
        string clipDevice;
        int attempts, traceCount;
        bool previewWasIconic;
        int appearanceStyle, appearanceLighting, appearanceFinish;
        bool appearanceGlow;
        string appearanceAccent;
        Settings currentSettings;

        internal NativeThumbnailPeek(Func<ShelfWindow, bool> allowed, Func<string, bool> appExcluded)
        {
            this.allowed = allowed;
            peek = new ShelfPeek(StillEligible, previewMinimized: true);
            try {
                ShellCards.VerifyReaderAvailable();
                var ui = SynchronizationContext.Current as System.Windows.Forms.WindowsFormsSynchronizationContext
                    ?? new System.Windows.Forms.WindowsFormsSynchronizationContext();
                reader = new PreviewTester(integrated: true, prepareOnUi: activate => ui.Post(delegate {
                    try { PreparePendingFocus(); }
                    catch (Exception) { Clear("preview handoff unavailable"); }
                    finally { activate(); }
                }, null), appExcluded: appExcluded);
                reader.Start();
            } catch {
                try { if (reader != null) reader.Dispose(); }
                finally { peek.Dispose(); }
                throw;
            }
        }

        internal IFocusIndicatorHandoff FocusFrameHandoff { get { return handoff == null ? null : this; } }
        internal bool ReaderActive { get { return reader.ReaderActive; } }
        internal bool TaskbarIsCurrent() { return reader.TaskbarIsCurrent(); }
        internal long InteractionVersion { get { return reader.InteractionVersion; } }
        internal bool OwnsWindow(IntPtr window) { return peek.OwnsWindow(window); }
        internal PreviewTester.HoverSnapshot CardAt(TaskbarMover.Point point)
        { return reader.CardAt(new NativeTaskbar.Pixel { X = point.X, Y = point.Y }); }

        bool HandoffReady { get { return (!peek.HoldingForFocus || peek.FocusHandoffReady) && Confirmed(); } }
        bool IFocusIndicatorHandoff.Ready { get { return HandoffReady; } }
        double? IFocusIndicatorHandoff.PhaseFor(FocusedWindowSnapshot target)
        {
            if (handoff == null || target == null || handoff.InteractionVersion != reader.InteractionVersion ||
                target.Window != source.Handle || target.Process != source.Process ||
                WindowStatePolicy.WorkerStarted(target) != source.ProcessStarted) return null;
            // The click owns a reveal that already ran. If Explorer retires the preview
            // surface, a replacement for this same window must start fully drawn.
            return ((IFocusIndicatorHandoff)peek).PhaseFor(target) ?? handoffPhase;
        }
        FocusIndicatorSurface IFocusIndicatorHandoff.Adopt(FocusIndicatorVisual visual, Action<IFocusIndicatorSurface, Exception> stopped)
        {
            if (!Confirmed()) return null;
            var adopted = ((IFocusIndicatorHandoff)peek).Adopt(visual, stopped);
            if (adopted != null) {
                frameAdopted = true;
                Trace("adopt", handoff.Window, adopted.Handle, visual.AccentColor);
            }
            return adopted;
        }

        internal void Update(Settings settings, bool interactionAllowed, bool chooserVisible, bool administratorActive, bool nativeLeftClickEnabled)
        {
            currentSettings = settings;
            reader.AdministratorActive = administratorActive;
            bool rightClickEnabled = interactionAllowed && !chooserVisible;
            bool desktopAllowed = (rightClickEnabled || nativeLeftClickEnabled) && FocusIndicatorNative.DesktopAllowed();
            reader.SetConsumers(rightClickEnabled && desktopAllowed, nativeLeftClickEnabled && desktopAllowed);
            bool canShow = reader.RightClickEnabled && FocusAppearance.FrameStyle(settings.FocusIndicatorStyle) != FocusIndicatorMode.Off;
            if (!canShow) { dismissedHover = null; Clear("disabled"); return; }
            PreparePendingFocus();

            IntPtr foreground = FocusedWindowNative.Foreground();
            long now = clock.ElapsedMilliseconds;
            if (handoff != null) {
                UpdateHandoff(foreground, now, settings);
                return;
            }

            // Explorer never receives our owned button-down. Its async button
            // state can therefore still say "up" throughout a physical press.
            var press = reader.HeldFocus;
            if (source != null && press != null && SameCard(hover, press.Hover) &&
                foreground == press.OriginalForeground && foreground == hoverForeground && AppearanceMatches(settings) &&
                FrameClipCurrent() && StillEligible(source)) return;

            var next = reader.GetHover();
            if (next == null) { dismissedHover = null; Clear("left card"); return; }
            if (SameCard(dismissedHover, next)) return;
            dismissedHover = null;
            if (KeyDown(1) || KeyDown(4) || KeyDown(27)) {
                dismissedHover = next;
                Clear("other input");
                return;
            }
            long interaction = reader.InteractionVersion;
            bool rightHeld = KeyDown(2);
            if (!SameCard(hover, next) || hoverForeground != foreground || !AppearanceMatches(settings) ||
                (hoverInteraction != interaction && !rightHeld) || (source != null && !PreviewCurrent())) {
                Clear("card, input, appearance or source changed");
                hover = next;
                hoverForeground = foreground;
                RememberAppearance(settings);
            }
            hoverInteraction = interaction;
            if (peek.IsVisible || rightHeld || attempts >= 3 ||
                (attempts == 0 ? !dwell.Update(0, now, true) : now < nextAttemptAt)) return;

            attempts++;
            nextAttemptAt = now + 200;
            ShowPreview(next, foreground, settings);
        }

        void ShowPreview(PreviewTester.HoverSnapshot next, IntPtr foreground, Settings settings)
        {
            ShelfWindow candidate;
            Rectangle bounds;
            if (!WindowShelfCatalog.TryReadWindow(next.Window, true, out candidate) || candidate.Process != next.Owner ||
                !StillEligible(candidate)) { TraceFirstFailure(next.Window, "source identity or eligibility"); return; }
            if (!ShelfPeekPlacement.TryRead(candidate, null, true, out bounds, previewMinimized: true) ||
                !TryReadMonitor(candidate.Handle, out clipDevice) || !TryFrameClip(clipDevice, out frameClip)) {
                TraceFirstFailure(next.Window, "placement"); return;
            }
            previewBounds = ShelfPeekPlacement.Place(bounds, frameClip, true);
            previewWasIconic = IsIconic(candidate.Handle);
            if (previewBounds.IsEmpty || FocusedWindowNative.Foreground() != foreground || !SameCard(next, reader.GetHover())) {
                TraceFirstFailure(next.Window, "card or foreground changed"); return;
            }
            if (!peek.Show(candidate, previewBounds, next.Popup, settings, frameClip) || !peek.HasPreviewFrame) {
                peek.Hide();
                TraceFirstFailure(next.Window, "thumbnail or frame unavailable"); return;
            }
            source = candidate;
            reader.HandoffPreviewWindow = candidate.Handle;
            Trace("show", candidate.Handle, peek.PreviewFrameHandle, FocusAppearance.Hover(settings.AccentPreset, FocusIndicatorNative.Dark()));
        }

        void PreparePendingFocus()
        {
            var request = reader.PendingFocus;
            if (request == null || request.Sequence == acknowledged) return;
            acknowledged = request.Sequence;
            var settings = currentSettings;
            if (!reader.RightClickEnabled || settings == null || !FocusIndicatorNative.DesktopAllowed() ||
                FocusAppearance.FrameStyle(settings.FocusIndicatorStyle) == FocusIndicatorMode.Off) return;
            if (handoff != null || hover == null || source == null || !peek.HasPreviewFrame || !AppearanceMatches(settings) ||
                request.Window != source.Handle || !SameCard(hover, request.Hover) ||
                request.OriginalForeground != hoverForeground || FocusedWindowNative.Foreground() != hoverForeground ||
                request.InteractionVersion != reader.InteractionVersion || !StillEligible(source) || !FrameClipCurrent()) return;

            long now = clock.ElapsedMilliseconds;
            if (!peek.BeginFocusHandoff(source, request.OriginalForeground, now,
                foreground => reader.IsShellFocusTransition(request, foreground))) return;
            handoffPhase = peek.FocusHandoffEnergyPhase;
            handoff = request;
            dismissedHover = hover;
            handoffStarted = now;
            Trace("handoff", request.Window, peek.PreviewFrameHandle, FocusAppearance.Hover(settings.AccentPreset, FocusIndicatorNative.Dark()));
        }

        void UpdateHandoff(IntPtr foreground, long now, Settings settings)
        {
            if (handoff.InteractionVersion != reader.InteractionVersion) { Clear("new input"); return; }
            if (now - handoffStarted >= ShelfFocusHandoff.TimeoutMilliseconds) { Clear("focus deadline"); return; }
            if (!AppearanceMatches(settings) || !FrameClipCurrent() || !StillEligible(source)) { Clear("source or settings changed"); return; }
            if (foreground != IntPtr.Zero && foreground != handoff.OriginalForeground && foreground != handoff.Window &&
                !reader.IsShellFocusTransition(handoff, foreground)) {
                Clear("another app took focus"); return;
            }
#if SCOPED_QA_REPLAY
            if (foreground == handoff.Hover.InputSite && foreground != IntPtr.Zero)
                Trace("observed thumbnail input site", handoff.Window, peek.PreviewFrameHandle, Color.Empty);
#endif

            var result = reader.LastFocusResult;
            if (result != null && result.Sequence == handoff.Sequence && !result.Succeeded && !handoff.CardInvoked &&
                handoff.OriginalForeground != handoff.Window) { Clear("click " + result.Reason); return; }

            if (peek.HoldingForFocus && !peek.KeepFocusHandoff(foreground, now) && !peek.FocusHandoffReady) {
                Trace("preview released: " + peek.FocusHandoffObservationFailure, handoff.Window, peek.PreviewFrameHandle, Color.Empty);
                peek.Hide();
            }
        }

        internal void CompleteHandoff(IntPtr frame)
        {
            if (handoff == null || !HandoffReady) return;
            if (frame != IntPtr.Zero && Native.IsWindowVisible(frame) && FocusedWindowNative.Foreground() == handoff.Window &&
                FocusIndicatorSurface.MarksFocusSurface(frame, handoff.Window)) Clear(frameAdopted ? "focus confirmed" : "continued on replacement frame");
        }

        bool Confirmed()
        {
            if (handoff == null || handoff.InteractionVersion != reader.InteractionVersion) return false;
            var result = reader.LastFocusResult;
            bool succeeded = result != null && result.Sequence == handoff.Sequence && result.Succeeded;
            return (succeeded || handoff.CardInvoked || handoff.OriginalForeground == handoff.Window) &&
                FocusTarget.KeyboardFocusVerified(handoff.Window) &&
                String.Equals(clipDevice, ShelfPreviewAction.ReadLocationSourceDevice(source), StringComparison.OrdinalIgnoreCase);
        }

        bool StillEligible(ShelfWindow candidate)
        {
            uint process;
            return candidate != null && Native.GetWindowThreadProcessId(candidate.Handle, out process) != 0 &&
                process == candidate.Process && NativeProcessIdentity.Started(process) == candidate.ProcessStarted &&
                PreviewTester.SupportsWindow(process, candidate.Handle) && allowed(candidate);
        }

        bool FrameClipCurrent()
        {
            string currentDevice;
            if (handoff == null && (source == null || !TryReadMonitor(source.Handle, out currentDevice) ||
                !String.Equals(clipDevice, currentDevice, StringComparison.OrdinalIgnoreCase))) return false;
            Rectangle current;
            return TryFrameClip(clipDevice, out current) && current == frameClip;
        }

        bool PreviewCurrent()
        {
            Rectangle bounds;
            return peek.IsVisible && peek.HasPreviewFrame && StillEligible(source) &&
                IsIconic(source.Handle) == previewWasIconic && FrameClipCurrent() &&
                ShelfPeekPlacement.TryRead(source, null, true, out bounds, previewMinimized: true) &&
                ShelfPeekPlacement.Place(bounds, frameClip, true) == previewBounds;
        }

        static bool TryReadMonitor(IntPtr window, out string device)
        {
            var monitor = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            device = null;
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(window, IsIconic(window) ? 0u : 2u), ref monitor)) return false;
            device = monitor.Device;
            return !String.IsNullOrEmpty(device);
        }

        static bool TryFrameClip(string device, out Rectangle clip)
        {
            clip = Rectangle.Empty;
            Native.MonitorInfo monitor;
            if (String.IsNullOrEmpty(device) || !Native.TryMonitor(device, out monitor)) return false;
            clip = Bounds(monitor.Work);
            // An auto-hidden taskbar can reappear inside its monitor work area.
            // Clip the image and halo below its live edge on every observation.
            foreach (var bar in Native.Bars()) {
                Native.Rect rect;
                if (bar.Visible && Native.GetWindowRect(new IntPtr(bar.Handle), out rect)) clip = Exclude(clip, Bounds(rect));
            }
            return clip.Width > 0 && clip.Height > 0;
        }

        static Rectangle Bounds(Native.Rect rect)
        { return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom); }

        static Rectangle Exclude(Rectangle allowed, Rectangle bar)
        {
            Rectangle overlap = Rectangle.Intersect(allowed, bar);
            if (overlap.Width <= 0 || overlap.Height <= 0) return allowed;
            if (overlap.Width >= overlap.Height) {
                if (overlap.Top - allowed.Top >= allowed.Bottom - overlap.Bottom)
                    return Rectangle.FromLTRB(allowed.Left, allowed.Top, allowed.Right, overlap.Top);
                return Rectangle.FromLTRB(allowed.Left, overlap.Bottom, allowed.Right, allowed.Bottom);
            }
            if (overlap.Left - allowed.Left >= allowed.Right - overlap.Right)
                return Rectangle.FromLTRB(allowed.Left, allowed.Top, overlap.Left, allowed.Bottom);
            return Rectangle.FromLTRB(overlap.Right, allowed.Top, allowed.Right, allowed.Bottom);
        }

        static bool KeyDown(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

        static bool SameCard(PreviewTester.HoverSnapshot first, PreviewTester.HoverSnapshot second)
        {
            return first != null && second != null && first.Window == second.Window && first.Popup == second.Popup &&
                first.Body == second.Body && first.Outer == second.Outer && first.Owner == second.Owner && first.Revision == second.Revision;
        }

        bool AppearanceMatches(Settings settings)
        {
            return appearanceStyle == settings.FocusIndicatorStyle && appearanceGlow == settings.FocusIndicatorGlow &&
                appearanceLighting == settings.FocusIndicatorLighting && appearanceFinish == settings.FocusIndicatorFinish &&
                appearanceAccent == settings.AccentPreset;
        }

        void RememberAppearance(Settings settings)
        {
            appearanceStyle = settings.FocusIndicatorStyle;
            appearanceGlow = settings.FocusIndicatorGlow;
            appearanceLighting = settings.FocusIndicatorLighting;
            appearanceFinish = settings.FocusIndicatorFinish;
            appearanceAccent = settings.AccentPreset;
        }

        void TraceFirstFailure(IntPtr window, string reason)
        { if (attempts == 1) Trace("preview unavailable: " + reason, window, IntPtr.Zero, Color.Empty); }

        void Trace(string stage, IntPtr window, IntPtr frame, Color accent)
        {
            if (String.IsNullOrEmpty(tracePath) || traceCount >= 256) return;
            traceCount++;
            string line = clock.ElapsedMilliseconds + "ms " + stage + " source=" + window + " frame=" + frame +
                (accent.IsEmpty ? "" : " accent=#" + (accent.ToArgb() & 0xffffff).ToString("X6")) + Environment.NewLine;
            ThreadPool.QueueUserWorkItem(delegate {
                try { lock (traceGate) File.AppendAllText(tracePath, line); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
            });
        }

        void Clear(string reason)
        {
            if (source != null) Trace("clear " + reason, source.Handle, peek.PreviewFrameHandle, Color.Empty);
            reader.HandoffPreviewWindow = IntPtr.Zero;
            handoff = null;
            frameAdopted = false;
            handoffPhase = null;
            hover = null;
            source = null;
            frameClip = Rectangle.Empty;
            clipDevice = null;
            attempts = 0;
            dwell.Reset();
            if (peek.IsVisible || peek.HoldingForFocus) peek.Hide();
        }

        internal void Suspend()
        {
            reader.SetConsumers(false, false);
            dismissedHover = null;
            Clear("suspended");
        }

        public void Dispose()
        {
            try { Suspend(); }
            finally {
                try { reader.Dispose(); }
                finally { peek.Dispose(); }
            }
        }
    }
}
