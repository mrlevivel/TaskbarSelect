using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class ShelfPeekTests
    {
        sealed class FakeApi : IShelfThumbnailApi
        {
            internal int Registered, Released, Updated, RegisterResult, QueryResult, UpdateResult;
            internal Size SourceSize = new Size(1920, 1080);
            internal Rectangle Destination;
            internal Action OnUpdate, OnUnregister;
            public int Register(IntPtr destination, IntPtr source, out IntPtr thumbnail)
            { Registered++; thumbnail = RegisterResult == 0 ? new IntPtr(77) : IntPtr.Zero; return RegisterResult; }
            public int Query(IntPtr thumbnail, out Size size) { size = SourceSize; return QueryResult; }
            public int Update(IntPtr thumbnail, Rectangle bounds, byte opacity)
            { Updated++; Destination = bounds; if (OnUpdate != null) OnUpdate(); return UpdateResult; }
            public void Unregister(IntPtr thumbnail) { Released++; if (OnUnregister != null) OnUnregister(); }
        }

        sealed class FakeSurface : IShelfPeekSurface
        {
            internal int Created, Resized, Converted, Shown, Disposed, UpdatesAtConvert;
            internal int Hidden;
            internal bool CreateResult = true, ResizeResult = true, LayerResult = true, ShowResult = true;
            internal FakeApi Api;
            internal Rectangle Bounds;
            public IntPtr Handle { get { return Disposed == 0 && Created > 0 ? new IntPtr(88) : IntPtr.Zero; } }
            public bool Visible { get; private set; }
            public bool Create(Rectangle bounds, IntPtr chooser)
            {
                Created++; Bounds = bounds;
                return CreateResult;
            }
            public bool Resize(Rectangle bounds)
            { Resized++; Bounds = bounds; return ResizeResult; }
            public bool EnableClickThrough()
            { Converted++; UpdatesAtConvert = Api.Updated; return LayerResult; }
            public bool ShowBehind(IntPtr chooser)
            { Shown++; Visible = Converted > 0 && LayerResult && ShowResult; return Visible; }
            public bool TryFreeze() { return false; }
            public void Hide(IntPtr outline) { Visible = false; Hidden++; }
            public void Dispose() { Visible = false; Disposed++; }
        }

        static ShelfWindow Window()
        { return new ShelfWindow { Handle = new IntPtr(11), Process = 12, ProcessStarted = 1234, AppKey = "neutral:peek" }; }

        static ShelfPeek Peek(FakeApi api, FakeSurface surface, Func<ShelfWindow, bool> validate,
            Func<IntPtr, bool> visible, Func<Rectangle, bool> allowed)
        { surface.Api = api; return new ShelfPeek(validate, api, visible, allowed, delegate { return surface; }); }

        static void CheckPreviewFrame(Action<bool, string> assert, Rectangle bounds, Rectangle monitor)
        {
            Color teal = FocusAppearance.Hover("Teal", true);
            assert(teal.ToArgb() == Color.FromArgb(0xDD, 0x5C, 0x82).ToArgb() &&
                FocusAppearance.Hover("Original", true).ToArgb() == teal.ToArgb() &&
                FocusAppearance.Hover("unknown", true).ToArgb() == teal.ToArgb() &&
                FocusAppearance.Hover("Coral", true).ToArgb() == Color.FromArgb(0x80, 0xE1, 0xF1).ToArgb(),
                "Peek borders use the opposite hue of the configured accent, including the Teal alias and default fallback");

            var target = new FocusIndicatorTarget { Frame = bounds, Monitors = new[] { monitor }, Dpi = 96 };
            var settings = new Settings {
                AccentPreset = "Teal",
                FocusIndicatorFinish = (int)FocusFrameFinish.MutedEdge,
                FocusIndicatorLighting = (int)FocusLightingMode.EnergyFlow
            };
            assert(ShelfPeek.CreatePreviewFrame(target, settings, true, true) == null,
                "A disabled focus frame draws no Ghost Bar hover outline even with Energy flow saved");
            settings.FocusIndicatorStyle = (int)FocusIndicatorMode.InsetEdge;
            var visual = ShelfPeek.CreatePreviewFrame(target, settings, true, true);
            assert(visual != null && visual.Mode == FocusIndicatorMode.InsetEdge && visual.Finish == FocusFrameFinish.MutedEdge &&
                visual.Lighting == FocusLightingMode.EnergyFlow && visual.Target.Frame == bounds &&
                visual.AccentColor.ToArgb() == teal.ToArgb() && visual.Outer.ToArgb() == FocusAppearance.Neutral(true).ToArgb() &&
                visual.GlowWidth > 0 && visual.GlowColor.A > 0 && (visual.GlowColor.ToArgb() & 0xFFFFFF) == (teal.ToArgb() & 0xFFFFFF),
                "Muted edge with Energy flow retains the neutral outer edge and uses the complementary hue for its lighting");

            settings.FocusIndicatorFinish = (int)FocusFrameFinish.AccentOutline;
            visual = ShelfPeek.CreatePreviewFrame(target, settings, true, true);
            assert(visual != null && visual.Finish == FocusFrameFinish.AccentOutline && visual.Lighting == FocusLightingMode.EnergyFlow &&
                visual.Outer.ToArgb() == teal.ToArgb() && visual.Inner.ToArgb() == teal.ToArgb(),
                "The accent outline setting carries through to the preview in the complementary hue");

            visual = ShelfPeek.CreatePreviewFrame(target, settings, true, false);
            assert(visual != null && visual.Finish == FocusFrameFinish.AccentOutline && visual.Lighting == FocusLightingMode.None &&
                visual.GlowWidth == 0 && visual.GlowColor.IsEmpty,
                "Disabling decorative lighting retains the selected frame finish without a halo");

            foreach (FocusLightingMode light in Enum.GetValues(typeof(FocusLightingMode))) {
                settings.FocusIndicatorLighting = (int)light;
                foreach (var finish in new[] { FocusFrameFinish.MutedEdge, FocusFrameFinish.AccentOutline }) {
                    settings.FocusIndicatorFinish = (int)finish;
                    var peek = ShelfPeek.CreatePreviewFrame(target, settings, true, true);
                    var live = FocusIndicatorVisual.Create(target, FocusIndicatorMode.InsetEdge, "Teal", true, false, (int)light, (int)finish);
                    assert(peek != null && peek.SameShape(live) && peek.Lighting == live.Lighting && peek.Finish == finish &&
                        peek.AccentColor.ToArgb() == teal.ToArgb() && live.AccentColor.ToArgb() != peek.AccentColor.ToArgb(),
                        "A complementary preview can recolor in place for " + light + "/" + finish);
                }
            }
            var legacy = new Settings { AccentPreset = "Teal", FocusIndicatorStyle = (int)FocusIndicatorMode.MutedFrame, FocusIndicatorGlow = true };
            visual = ShelfPeek.CreatePreviewFrame(target, legacy, false, true);
            assert(visual != null && visual.Finish == FocusFrameFinish.MutedEdge && visual.Lighting == FocusLightingMode.SubtleGlow &&
                visual.Outer.ToArgb() == FocusAppearance.Neutral(false).ToArgb(),
                "A legacy glow preference resolves to Soft glow with the light theme's muted edge");
        }

        internal static void Run(Action<bool, string> assert)
        {
            var area = new Rectangle(-1920, 0, 1920, 1040);
            var bounds = new Rectangle(-1600, 100, 800, 600);
            Func<Rectangle, bool> allowed = delegate(Rectangle rectangle) { return area.Contains(rectangle); };
            var source = Window();
            var api = new FakeApi(); var surface = new FakeSurface(); bool valid = true, visible = true;
            using (var peek = Peek(api, surface, delegate { return valid; }, delegate { return visible; }, allowed)) {
                assert(!peek.Show(source, Rectangle.Empty, new IntPtr(9)) &&
                    !peek.Show(source, new Rectangle(-2000, 0, 800, 600), new IntPtr(9)) &&
                    !peek.Show(source, bounds, IntPtr.Zero) && surface.Created == 0,
                    "Empty, off-workarea and missing-chooser requests never create an overlay");
                visible = false;
                assert(!peek.Show(source, bounds, new IntPtr(9)) && api.Registered == 0,
                    "Hidden sources are refused before DWM registration");
                visible = true; valid = false;
                assert(!peek.Show(source, bounds, new IntPtr(9)) && api.Registered == 0,
                    "Invalid source identity is refused before DWM registration");
                valid = true;
                assert(peek.Show(source, bounds, new IntPtr(9), new Settings { FocusIndicatorStyle = (int)FocusIndicatorMode.Off }) &&
                    peek.IsVisible && !peek.HasPreviewFrame &&
                    peek.SourceHandle == source.Handle && peek.WindowHandle == new IntPtr(88),
                    "A valid source still shows its nonactivating live preview with Focus frame Off");
                var fitted = ShelfPreviewLayout.AspectFit(api.SourceSize, new Rectangle(Point.Empty, bounds.Size));
                assert(surface.Bounds == new Rectangle(bounds.X + fitted.X, bounds.Y + fitted.Y, fitted.Width, fitted.Height) &&
                    bounds.Contains(surface.Bounds) && api.Destination == new Rectangle(Point.Empty, fitted.Size),
                    "The entire overlay shrinks to the aspect-fit image, without blank margins or crop");
                assert(api.Registered == 1 && api.Released == 0 && api.Updated == 2,
                    "Registration and final fit both succeed before the overlay appears");
                assert(surface.Converted == 1 && surface.UpdatesAtConvert == 2 && surface.Shown == 1,
                    "Input passthrough is enabled after the first DWM presentation and before display");
                valid = false; peek.Check();
                assert(!peek.IsVisible && peek.SourceHandle == IntPtr.Zero && peek.WindowHandle == IntPtr.Zero &&
                    api.Released == 1 && surface.Disposed == 1,
                    "Invalidation releases the DWM handle and destroys the destination");
            }

            CheckPreviewFrame(assert, bounds, area);

            api = new FakeApi(); surface = new FakeSurface(); visible = true;
            bool visibleAtUnregister = true;
            api.OnUnregister = delegate { visibleAtUnregister = surface.Visible; };
            using (var peek = Peek(api, surface, delegate { return true; }, delegate { return visible; }, allowed)) {
                assert(peek.Show(source, bounds, new IntPtr(9)), "A visible source can be shown");
                visible = false; peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "A source that becomes hidden is removed on the live validation tick");
                peek.Hide(); peek.Hide();
                assert(api.Released == 1 && surface.Disposed == 1 && surface.Hidden == 1 && !visibleAtUnregister,
                    "The preview is hidden before its thumbnail is unregistered, and repeated hide is idempotent");
            }

            api = new FakeApi(); surface = new FakeSurface();
            using (var peek = Peek(api, surface, delegate { return true; }, delegate { return true; }, allowed)) {
                assert(peek.Show(source, bounds, new IntPtr(9)), "A bounded peek can be shown");
                area = Rectangle.Empty; peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "A changed work area removes the visible peek and its registration");
                area = new Rectangle(-1920, 0, 1920, 1040);
            }

            api = new FakeApi(); surface = new FakeSurface(); bool iconic = false;
            surface.Api = api;
            using (var peek = new ShelfPeek(delegate { return true; }, api, delegate { return true; },
                delegate { return iconic; }, allowed, delegate { return surface; })) {
                assert(peek.Show(source, bounds, new IntPtr(9)), "A non-iconic source can be shown");
                iconic = true; peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "A newly minimized source drops the full-size peek");
            }

            api = new FakeApi(); surface = new FakeSurface { Api = api }; iconic = true; visible = false;
            using (var peek = new ShelfPeek(delegate { return true; }, api, delegate { return visible; },
                delegate { return iconic; }, allowed, delegate { return surface; }, previewMinimized: true)) {
                assert(!peek.Show(source, bounds, new IntPtr(9)) && api.Registered == 0 && surface.Created == 0,
                    "Opting into minimized previews still rejects a hidden source before registration");
                visible = true;
                assert(peek.Show(source, bounds, new IntPtr(9)) && peek.IsVisible && api.Registered == 1,
                    "Opting in allows a verified visible minimized source to register and display");
                peek.Check();
                assert(peek.IsVisible && api.Released == 0, "An unchanged minimized source stays previewable on refresh");
                api.OnUpdate = delegate { iconic = false; };
                peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "Restoring a minimized source during DWM refresh invalidates its preview bounds and releases the peek");
            }

            api = new FakeApi(); surface = new FakeSurface();
            using (var peek = Peek(api, surface, delegate { return true; }, delegate { return true; }, allowed)) {
                assert(peek.Show(source, bounds, new IntPtr(9)), "A stable source size can be shown");
                api.SourceSize = new Size(1600, 900); peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "A resized DWM source closes instead of stretching the cached aspect fit");
            }

            for (int failure = 0; failure < 8; failure++) {
                api = new FakeApi(); surface = new FakeSurface();
                if (failure == 0) surface.CreateResult = false;
                if (failure == 1) api.RegisterResult = -1;
                if (failure == 2) api.QueryResult = -1;
                if (failure == 3) api.SourceSize = Size.Empty;
                if (failure == 4) api.UpdateResult = -1;
                if (failure == 5) surface.ResizeResult = false;
                if (failure == 6) surface.LayerResult = false;
                if (failure == 7) surface.ShowResult = false;
                using (var peek = Peek(api, surface, delegate { return true; }, delegate { return true; }, allowed))
                    assert(!peek.Show(source, bounds, new IntPtr(9)) && !peek.IsVisible &&
                        api.Released == (failure >= 2 ? 1 : 0) && surface.Disposed == 1 &&
                        (failure != 6 || surface.Shown == 0),
                        "Failed surface or DWM steps leave no blank, blocking overlay or registration");
            }

            api = new FakeApi(); surface = new FakeSurface();
            using (var peek = Peek(api, surface, delegate { return true; }, delegate { return true; }, allowed)) {
                assert(peek.Show(source, bounds, new IntPtr(9)), "A valid peek can be disposed");
                api.UpdateResult = -1; peek.Check();
                assert(!peek.IsVisible && api.Released == 1 && surface.Disposed == 1,
                    "DWM update failure while visible closes and unregisters the peek");
            }

            api = new FakeApi(); surface = new FakeSurface(); valid = true;
            api.OnUpdate = delegate { valid = false; };
            using (var peek = Peek(api, surface, delegate { return valid; }, delegate { return true; }, allowed))
                assert(!peek.Show(source, bounds, new IntPtr(9)) && api.Released == 1 && surface.Disposed == 1 && surface.Shown == 0,
                    "Identity loss during DWM update never publishes the overlay");

            api = new FakeApi(); surface = new FakeSurface();
            using (var peek = Peek(api, surface, delegate { return true; }, delegate { return true; },
                delegate(Rectangle rectangle) { throw new InvalidOperationException(); }))
                assert(!peek.Show(source, bounds, new IntPtr(9)) && surface.Created == 0,
                    "A failed geometry preflight does not create a destination");

            api = new FakeApi(); surface = new FakeSurface();
            var disposedPeek = Peek(api, surface, delegate { return true; }, delegate { return true; }, allowed);
            assert(disposedPeek.Show(source, bounds, new IntPtr(9)), "A valid peek can start before disposal");
            disposedPeek.Dispose(); disposedPeek.Dispose();
            disposedPeek.Hide();
            assert(!disposedPeek.Show(source, bounds, new IntPtr(9)) && api.Released == 1 && surface.Disposed == 1,
                "Disposal and later hide are idempotent and prohibit reuse");
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);

        sealed class NeutralWindow : Form
        {
            internal NeutralWindow(Rectangle bounds, bool topmost)
            {
                Bounds = bounds; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
                TopMost = topmost; StartPosition = FormStartPosition.Manual; BackColor = Color.Teal;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            { get { var value = base.CreateParams; value.ExStyle |= 0x80 | 0x08000000; return value; } }
        }

        // Opt-in only: creates and touches owned neutral windows, never an existing user window.
        internal static void RunNative(Action<bool, string> assert)
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            var sourceBounds = new Rectangle(work.X + 24, work.Y + 24, 320, 180);
            var chooserBounds = new Rectangle(work.Right - 120, work.Bottom - 80, 96, 48);
            var peekBounds = new Rectangle(work.X + (work.Width - 480) / 2, work.Y + (work.Height - 300) / 2, 480, 300);
            using (var source = new NeutralWindow(sourceBounds, false))
            using (var chooser = new NeutralWindow(chooserBounds, true)) {
                source.Show(); chooser.Show();
                var identity = Window(); identity.Handle = source.Handle;
                using (var peek = new ShelfPeek(delegate(ShelfWindow window) { return window.Handle == source.Handle; })) {
                    var original = source.Bounds;
                    bool shown = peek.Show(identity, peekBounds, chooser.Handle);
                    assert(shown && peek.IsVisible, "Neutral native DWM peek appears on an owned live destination");
                    if (shown) {
                        int style = GetWindowLong(peek.WindowHandle, -16), extended = GetWindowLong(peek.WindowHandle, -20);
                        assert((style & ShelfPeekSurface.WindowStyle) == ShelfPeekSurface.WindowStyle &&
                            (extended & ShelfPeekSurface.PresentedExtendedStyle) == ShelfPeekSurface.PresentedExtendedStyle &&
                            !IsWindowEnabled(peek.WindowHandle),
                            "Peek is disabled, no-activate and layered-transparent after DWM setup");
                        assert(source.Bounds == original && source.Visible, "Peeking leaves the neutral source visible and unmoved");
                        peek.Hide();
                        assert(!peek.IsVisible && peek.WindowHandle == IntPtr.Zero, "Native hide removes the destination");
                    }
                }
            }
        }
    }
}
