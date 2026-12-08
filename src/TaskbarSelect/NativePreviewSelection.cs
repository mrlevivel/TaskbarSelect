using System;

namespace TaskbarSelect
{
    internal sealed class NativeThumbnailLeftSelection
    {
        internal enum Decision { Wait, Cancel, Move }

        // Keep the exact card for the same one-second restore window as a
        // verified Explorer preview. The deadline starts at release.
        internal const uint RestoreMilliseconds = 1000;
        readonly PreviewTester.HoverSnapshot pressed;
        readonly IntPtr monitor;
        readonly uint downTime;
        uint upTime;
        long releaseInputVersion;
        bool released, finished;

        internal NativeThumbnailLeftSelection(PreviewTester.HoverSnapshot pressed, IntPtr monitor, uint downTime)
        {
            this.pressed = pressed;
            this.monitor = monitor;
            this.downTime = downTime;
        }

        internal PreviewTester.HoverSnapshot Card { get { return pressed; } }

        internal void ForegroundChanged(IntPtr window, IntPtr original, uint time)
        {
            // A queued event from before release is not a new selection. Explorer
            // can also return to the original foreground while restoring the card.
            if (released && unchecked((int)(time - upTime)) >= 0 && window != IntPtr.Zero &&
                window != original && window != pressed.Popup && window != pressed.Window)
                finished = true;
        }

        internal bool Release(PreviewTester.HoverSnapshot hit, IntPtr releaseMonitor, bool validInput, uint time, long inputVersion = 0)
        {
            if (released || finished) return false;
            if (!validInput || inputVersion < 0 || monitor == IntPtr.Zero || releaseMonitor != monitor ||
                unchecked(time - downTime) >= TaskbarNativeSelection.GestureMilliseconds || hit == null ||
                pressed.Popup != hit.Popup || pressed.InputSite != hit.InputSite || pressed.Revision != hit.Revision ||
                pressed.Window != hit.Window || pressed.Owner != hit.Owner || pressed.Thread != hit.Thread ||
                pressed.Started != hit.Started || pressed.Body != hit.Body || pressed.Outer != hit.Outer) {
                finished = true;
                return false;
            }
            upTime = time;
            releaseInputVersion = inputVersion;
            released = true;
            return true;
        }

        internal Decision Observe(uint now, bool identityCurrent, IntPtr foreground, bool iconic, IntPtr sourceMonitor, long inputVersion = 0)
        {
            if (finished) return Decision.Cancel;
            if (!released) return Decision.Wait;
            if (identityCurrent && inputVersion == releaseInputVersion && unchecked(now - upTime) <= RestoreMilliseconds) {
                if (foreground != pressed.Window || iconic) return Decision.Wait;
                if (sourceMonitor != IntPtr.Zero && sourceMonitor != monitor) {
                    finished = true;
                    return Decision.Move;
                }
            }
            finished = true;
            return Decision.Cancel;
        }
    }

    // Explorer must be foreground on this popup, then activate a single
    // window after mouse-up.
    // Native event timestamps exclude queued events from before the click.
    internal sealed class NativePreviewSelection
    {
        readonly IntPtr preview;
        readonly uint pressed;
        uint released;
        bool hasRelease, sawPreview, conflicting, permitPopupReturn;
        IntPtr selected;

        internal NativePreviewSelection(IntPtr preview, uint pressed)
            : this(preview, pressed, IntPtr.Zero) { }

        internal NativePreviewSelection(IntPtr preview, uint pressed, IntPtr foregroundAtPress)
        {
            this.preview = preview;
            this.pressed = pressed;
            permitPopupReturn = preview != IntPtr.Zero && preview == foregroundAtPress;
            sawPreview = permitPopupReturn;
        }

        internal void Release(uint time, bool samePopupRelease = false)
        {
            if (hasRelease || Elapsed(time, pressed) < 0) return;
            released = time;
            hasRelease = true;
            if (samePopupRelease && preview != IntPtr.Zero) permitPopupReturn = sawPreview = true;
        }

        internal bool HasPopupProof { get { return sawPreview; } }

        internal void Observe(IntPtr window, uint time)
        {
            if (window == IntPtr.Zero || Elapsed(time, pressed) < 0) return;
            if (hasRelease && Elapsed(time, released) > 500) return;
            if (window == preview) {
                // Explorer can repeat an already-foreground popup event while
                // applying the click. The caller verifies the selected foreground.
                if (selected != IntPtr.Zero && !permitPopupReturn) conflicting = true;
                sawPreview = true;
                return;
            }
            if (!hasRelease || !sawPreview || Elapsed(time, released) < 0) return;
            if (selected != IntPtr.Zero && selected != window) conflicting = true;
            else selected = window;
        }

        internal IntPtr WindowAt(uint now)
        {
            return Elapsed(now, released) >= 0 && Elapsed(now, released) <= 500 ? ObservedWindow : IntPtr.Zero;
        }

        internal IntPtr ObservedWindow { get { return hasRelease && sawPreview && !conflicting ? selected : IntPtr.Zero; } }

        static int Elapsed(uint after, uint before) { return unchecked((int)(after - before)); }
    }
}
