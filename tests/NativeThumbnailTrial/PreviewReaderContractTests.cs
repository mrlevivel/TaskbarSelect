using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;

internal static class PreviewReaderContractTests
{
    const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    static FieldInfo ReaderField(string name) { return typeof(PreviewTester).GetField(name, PrivateInstance); }

    static PreviewTester UnhookedReader(AutoResetEvent wake)
    {
        // Exercise the production transitions without finding Explorer or registering global hooks.
        var reader = (PreviewTester)FormatterServices.GetUninitializedObject(typeof(PreviewTester));
        ReaderField("wakeGate").SetValue(reader, new object());
        ReaderField("wake").SetValue(reader, wake);
        return reader;
    }

    static object MakePress(PreviewTester.FocusRequest request)
    {
        var type = typeof(PreviewTester).GetNestedType("Press", BindingFlags.NonPublic);
        var press = Activator.CreateInstance(type, true);
        type.GetField("Request").SetValue(press, request);
        return press;
    }

    static PreviewTester.Match Card(int left, int hwnd, IntPtr inputSite = default(IntPtr), bool canInvoke = true)
    {
        return new PreviewTester.Match
        {
            Window = new IntPtr(hwnd), Owner = 123, Thread = 456,
            Card = new PreviewCard(new Rect(left, 0, 100, 100),
                new Rect(left + 10, 20, 80, 70), "Example", new ShellCards.PopupContext { Site = inputSite }, canInvoke)
        };
    }

    static PreviewTester.Match At(PreviewTester.Frame frame, int x, int y, bool requireInvoke = false)
    {
        return PreviewTester.Pick(frame, new NativeTaskbar.Pixel { X = x, Y = y }, requireInvoke);
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void VerifyPackagedReader()
    {
        Require(ShellCards.Read(IntPtr.Zero).Length == 0, "An invalid popup must produce no cards");
        bool guardCalled = false;
        Require(!ShellCards.Invoke(IntPtr.Zero, Card(0, 101).Card, () =>
        {
            guardCalled = true;
            return false;
        }), "The native reader must reject invocation on an invalid popup");
        Require(!guardCalled, "An invalid popup must never reach the invocation guard");

        // Read cannot return a valid native allocation without a real popup. Exercise the
        // production free binding with null to cover its export without inspecting a live popup.
        var freeCards = typeof(ShellCards).GetMethod("FreeMultiAppCards", BindingFlags.NonPublic | BindingFlags.Static);
        freeCards.Invoke(null, new object[] { IntPtr.Zero });
        ShellCards.CloseThreadCache();
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        internal uint Style;
        internal WindowProcedure Procedure;
        internal int ClassExtra, WindowExtra;
        internal IntPtr Instance, Icon, Cursor, Background;
        internal string MenuName, ClassName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClass(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool UnregisterClass(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string name, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern IntPtr SetParent(IntPtr window, IntPtr parent);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    static void VerifyInputSiteTransition()
    {
        const string popupClass = "XamlExplorerHostIslandWindow";
        const uint popupStyle = 0x80000000, childStyle = 0x40000000;
        var instance = GetModuleHandle(null);
        var windowClass = new WindowClass { Procedure = DefWindowProc, Instance = instance, ClassName = popupClass };
        Require(RegisterClass(ref windowClass) != 0, "Register the hidden popup fixture");
        IntPtr popup = IntPtr.Zero, unrelated = IntPtr.Zero;
        try
        {
            popup = CreateWindowEx(0, popupClass, null, popupStyle, 0, 0, 20, 20,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            unrelated = CreateWindowEx(0, popupClass, null, popupStyle, 0, 0, 20, 20,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            var site = CreateWindowEx(0, "Static", null, childStyle, 0, 0, 10, 10,
                popup, IntPtr.Zero, instance, IntPtr.Zero);
            var differentSite = CreateWindowEx(0, "Static", null, childStyle, 0, 0, 10, 10,
                popup, IntPtr.Zero, instance, IntPtr.Zero);
            Require(popup != IntPtr.Zero && unrelated != IntPtr.Zero && site != IntPtr.Zero &&
                differentSite != IntPtr.Zero, "Create the hidden same-process popup and InputSite fixtures");

            var frame = new PreviewTester.Frame { Popup = popup };
            var hover = new PreviewTester.HoverSnapshot(frame, Card(0, 101, site));
            var request = new PreviewTester.FocusRequest(hover, new IntPtr(5), 1, 0, popup);
            Require(request.Hover.InputSite == site, "Focus request must retain the InputSite of the chosen card");

            // Seed the captured gesture without starting hooks or inspecting the real taskbar.
            using (var wake = new AutoResetEvent(false))
            {
                var tester = UnhookedReader(wake);
                tester.SetConsumers(true, false);
                ReaderField("shell").SetValue(tester, NativeTaskbar.Owner(popup));
                ReaderField("active").SetValue(tester, MakePress(request));

                Require(!tester.IsShellFocusTransition(request, site), "InputSite cannot authorize a transition before dispatch");
                request.CardDispatching = true;
                Require(tester.IsShellFocusTransition(request, site), "Exact captured popup descendant is an allowed transition");
                Require(!tester.IsShellFocusTransition(request, differentSite), "Another child of the same popup is rejected");
                Require(!tester.IsShellFocusTransition(request, unrelated), "An unrelated window of the same process and class is rejected");
                Require(SetParent(site, unrelated) == popup, "Move the InputSite to the other hidden popup");
                Require(!tester.IsShellFocusTransition(request, site), "The exact InputSite must still belong to its captured popup");
                Require(SetParent(site, popup) == unrelated, "Return the InputSite to its original hidden popup");
                Require(DestroyWindow(popup), "Destroy the hidden popup and its children");
                popup = IntPtr.Zero;
                Require(!tester.IsShellFocusTransition(request, site), "A stale captured InputSite is rejected");
            }
        }
        finally
        {
            if (popup != IntPtr.Zero) DestroyWindow(popup);
            if (unrelated != IntPtr.Zero) DestroyWindow(unrelated);
            UnregisterClass(popupClass, instance);
            GC.KeepAlive(windowClass.Procedure);
        }
    }

    static void VerifyReaderDemand()
    {
        using (var wake = new AutoResetEvent(false))
        {
            var tester = UnhookedReader(wake);
            Require(!tester.ReaderActive && !wake.WaitOne(0), "An inactive reader has no poll demand");
            tester.SetConsumers(true, true);
            Require(tester.ReaderActive && tester.RightClickEnabled && wake.WaitOne(0), "Consumer demand wakes the reader immediately");
            var frame = new PreviewTester.Frame { Generation = (int)ReaderField("generation").GetValue(tester) };
            var request = new PreviewTester.FocusRequest(new PreviewTester.HoverSnapshot(frame, Card(0, 101)),
                new IntPtr(5), 1, tester.InteractionVersion);
            var held = MakePress(request);
            ReaderField("held").SetValue(tester, held);
            ReaderField("active").SetValue(tester, MakePress(request));
            ReaderField("lastFocus").SetValue(tester, request);
            ReaderField("frame").SetValue(tester, frame);
            Require(tester.HeldFocus == request && tester.PendingFocus == request, "Both kinds of request are observable when enabled");

            tester.SetConsumers(false, true);
            Require(tester.ReaderActive && !tester.RightClickEnabled && wake.WaitOne(0), "A native left-click-only consumer keeps reading");
            Require(tester.HeldFocus == null && tester.PendingFocus == null && tester.LastFocus == null && tester.RightClickOwned,
                "Disabling right-click cancels focus and keeps ownership of the suppressed down until its up packet");
            Require(tester.InteractionVersion == request.InteractionVersion && ReaderField("frame").GetValue(tester) == frame,
                "A right-click-only suspension preserves left-click evidence");

            tester.SetConsumers(false, false);
            Require(!tester.ReaderActive && wake.WaitOne(0) && ReaderField("frame").GetValue(tester) == null &&
                tester.InteractionVersion != request.InteractionVersion, "The last consumer leaving wakes the worker to discard cached evidence");
            int pausedGeneration = (int)ReaderField("generation").GetValue(tester);
            tester.SetConsumers(false, false);
            Require(!wake.WaitOne(0) && (int)ReaderField("generation").GetValue(tester) == pausedGeneration,
                "Repeated inactive updates do not wake the idle worker");
            tester.SetConsumers(false, true);
            Require(tester.ReaderActive && !tester.RightClickEnabled && wake.WaitOne(0) &&
                pausedGeneration != (int)ReaderField("generation").GetValue(tester) && ReaderField("frame").GetValue(tester) == null,
                "Native left-click can resume from pause with a fresh generation");
            tester.SetConsumers(true, true);
            Require(tester.HeldFocus == null && tester.PendingFocus == null, "Resume cannot resurrect an old focus request");
        }
    }

    static void VerifyRightClickEligibility()
    {
        var match = Card(0, 101);
        var rules = new TaskbarSelect.AppRule[0];
        Func<string, bool> excluded = key => TaskbarSelect.AppCatalog.Matches(rules, key);
        Require(!PreviewTester.EligibleForIntegration(null, excluded, false), "An unmatched card must leave right-click to Windows");
        Require(!PreviewTester.EligibleForIntegration(match, excluded, false), "A matched HWND without an app identity must leave right-click to Windows");
        match.AppKey = "exe:Example.exe";
        Require(PreviewTester.EligibleForIntegration(match, excluded, false), "A freshly identified, nonexcluded card is eligible on its first frame");

        rules = new[] { new TaskbarSelect.AppRule { Key = "EXE:example.exe" } };
        Require(!PreviewTester.EligibleForIntegration(match, excluded, false), "A changed exclusion must apply even to a cached card");
        rules = new TaskbarSelect.AppRule[0];
        match.RequiresAdministrator = true;
        Require(!PreviewTester.EligibleForIntegration(match, excluded, true), "An administrator-owned card must leave right-click to Windows");
        Require(PreviewTester.EligibleForIntegration(match, excluded, false), "With administrator support off, retain the native focus path for elevation");
    }

    static WindowCatalog.Candidate FixtureWindow(int handle, string caption)
    {
        return new WindowCatalog.Candidate { Window = new IntPtr(handle), Caption = caption, Process = 10,
            Thread = 20, Started = 30, ClassName = "FixtureWindow", IdentityReadable = true };
    }

    static PreviewCard[] FixtureCards(params string[] captions)
    {
        var cards = new PreviewCard[captions.Length];
        for (int i = 0; i < captions.Length; i++)
            cards[i] = new PreviewCard(new Rect(i * 100, 0, 100, 100), new Rect(i * 100 + 10, 20, 80, 70),
                captions[i], default(ShellCards.PopupContext));
        return cards;
    }

    static PreviewTester.Frame EmptyFrame(PreviewCard[] cards)
    {
        return new PreviewTester.Frame { Bounds = new Rect(0, 0, cards.Length * 100, 100),
            Items = new PreviewTester.Match[cards.Length] };
    }

    // No HWND queries or shell hooks. Only the native enumeration boundary is
    // replaced, so group planning, ambiguity, observation and revalidation run.
    static void VerifyBatchedReader()
    {
        using (var wake = new AutoResetEvent(false))
        {
            var reader = UnhookedReader(wake);
            reader.SetConsumers(true, true);
            int generation = (int)ReaderField("generation").GetValue(reader);
            Func<bool> current = () => reader.ReaderActive && generation == (int)ReaderField("generation").GetValue(reader);
            var cards = FixtureCards("A", "a", "Longer caption", "D", "E", "F", "G", "H");
            var map = EmptyFrame(cards);
            int scans = 0;
            int matched = reader.ReadMatches(map, cards, null, current, delegate(WindowCatalog.CaptionBatch query, Func<bool> valid)
            {
                scans++;
                Require(valid() && query.BufferSize == "Longer caption".Length + 2 &&
                    !query.WantsLength(query.BufferSize - 1), "A truncated longer title cannot match a requested prefix");
                for (int i = cards.Length - 1; i >= 0; i--)
                {
                    Require(query.Wants(cards[i].Caption), "One enumeration receives every requested title");
                    query.Record(FixtureWindow(6000 + i, cards[i].Caption));
                }
                return true;
            });
            Require(scans == 1 && matched == cards.Length, "Eight uncached unique titles need one enumeration");
            for (int i = 0; i < cards.Length; i++)
                Require(map.Items[i].Window == new IntPtr(6000 + i) && map.Items[i].Started == 30,
                    "Card order and case-sensitive title matching survive reversed window order");

            int clickScans = 0;
            WindowCatalog.WindowScan verify = delegate(WindowCatalog.CaptionBatch query, Func<bool> valid)
            {
                clickScans++;
                Require(query.Wants("A") && !query.Wants("a"), "Click validation requests only the original caption");
                var candidate = FixtureWindow(6000, "A");
                if (clickScans == 2) candidate.Started++;
                query.Record(candidate);
                if (clickScans == 3) query.Record(FixtureWindow(6020, "A"));
                return true;
            };
            Require(WindowCatalog.IsSame(new IntPtr(6000), "A", verify) &&
                !WindowCatalog.IsSame(new IntPtr(6000), "A", verify) &&
                !WindowCatalog.IsSame(new IntPtr(6000), "A", verify) && clickScans == 3,
                "Every click validation rescans and rejects a changed process lifetime or a new duplicate");

            cards = FixtureCards("Twin", "Twin", "Independent", "Two windows", "Unreadable first", "Unreadable last",
                "", "Bad\ncaption", new string('x', 1024), "Same HWND 1", "Same HWND 2", "Reused");
            map = EmptyFrame(cards);
            matched = reader.ReadMatches(map, cards, null, current, delegate(WindowCatalog.CaptionBatch query, Func<bool> valid)
            {
                Require(!query.Wants("Twin") && !query.Wants("") && !query.Wants("Bad\ncaption") &&
                    !query.Wants(cards[8].Caption), "Ambiguous and invalid card titles are never queried");
                query.Record(FixtureWindow(6100, "Independent"));
                query.Record(FixtureWindow(6101, "Two windows"));
                query.Record(FixtureWindow(6102, "Two windows"));
                query.Record(new WindowCatalog.Candidate { Caption = "Unreadable first" });
                query.Record(FixtureWindow(6103, "Unreadable first"));
                query.Record(FixtureWindow(6104, "Unreadable last"));
                query.Record(new WindowCatalog.Candidate { Caption = "Unreadable last" });
                query.Record(FixtureWindow(6105, "Same HWND 1"));
                var conflict = FixtureWindow(6105, "Same HWND 2");
                conflict.Thread++;
                query.Record(conflict);
                var reused = FixtureWindow(6000, "Reused");
                reused.Thread++;
                query.Record(reused);
                return true;
            });
            Require(matched == 1 && At(map, 210, 20, true).Window == new IntPtr(6100),
                "An independent neighbor still resolves when other titles or identities are ambiguous");
            for (int i = 0; i < cards.Length; i++)
                if (i != 2) Require(map.Items[i].Card == cards[i] && At(map, i * 100 + 10, 20) == null,
                    "Unresolved, repeated and invalid identities retain their occupied rectangles");

            WindowCatalog.WindowScan forbidden = delegate { throw new InvalidOperationException("Unexpected enumeration"); };
            Require(!WindowCatalog.IsSame(new IntPtr(6105), "Same HWND 1", forbidden) &&
                !WindowCatalog.IsSame(new IntPtr(6105), "Same HWND 2", forbidden),
                "A conflicting handle cannot publish either identity as a click observation");
            cards = FixtureCards("Duplicate", "Duplicate", " ", "");
            map = EmptyFrame(cards);
            Require(reader.ReadMatches(map, cards, null, current, forbidden) == 0,
                "No desktop enumeration for a group with no usable unique captions");
            cards = FixtureCards("Partial");
            map = EmptyFrame(cards);
            Require(reader.ReadMatches(map, cards, null, current, delegate(WindowCatalog.CaptionBatch query, Func<bool> valid)
            {
                query.Record(FixtureWindow(6200, "Partial"));
                return false;
            }) == 0 && At(map, 10, 20) == null && !WindowCatalog.IsSame(new IntPtr(6200), "Partial", forbidden),
                "Failed enumeration discards partial results before recording any observation");
            Require(reader.ReadMatches(EmptyFrame(cards), cards, map, current, forbidden) == 0,
                "A cached unresolved frame skips enumeration");
            Require(reader.ReadMatches(EmptyFrame(cards), cards, null, current, delegate(WindowCatalog.CaptionBatch query, Func<bool> valid)
            {
                query.Record(FixtureWindow(6201, "Partial"));
                reader.SetConsumers(false, false);
                reader.SetConsumers(true, true);
                Require(!valid(), "A pause and resume invalidate the in-flight group generation");
                return true;
            }) < 0 && !WindowCatalog.IsSame(new IntPtr(6201), "Partial", forbidden),
                "A cancelled enumeration cannot publish an old frame or refresh click evidence");
        }
    }

    static void VerifyCandidateProcessLifetime()
    {
        const string caption = "Native thumbnail process lifetime fixture";
        const uint popupStyle = 0x80000000;
        var window = CreateWindowEx(0, "Static", caption, popupStyle, 0, 0, 20, 20,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        Require(window != IntPtr.Zero, "Create the hidden process lifetime fixture");
        try
        {
            // A hidden window supplies a real HWND and process lifetime without querying the virtual desktop.
            var readIdentity = typeof(WindowCatalog).GetMethod("ReadIdentity", BindingFlags.NonPublic | BindingFlags.Static);
            var candidate = (WindowCatalog.Candidate)readIdentity.Invoke(null, new object[] { window, caption, null });
            var owner = NativeTaskbar.Owner(window);
            var started = TaskbarSelect.NativeProcessIdentity.Started(owner);
            Require(candidate.Process == owner && started > 0, "Read the fixture's real process identity");
            Require(candidate.Started == started,
                "Native thumbnail matching and focus validation must agree on the same process creation timestamp");
        }
        finally { DestroyWindow(window); }
    }

    internal static void Main()
    {
        VerifyPackagedReader();
        var first = Card(0, 101);
        var second = Card(100, 102);
        var frame = new PreviewTester.Frame
        {
            Popup = new IntPtr(3), Bounds = new Rect(0, 0, 200, 100),
            Generation = 7, Items = new[] { first, second }
        };
        Require(At(frame, 10, 20) == first, "First interior point must select the first card");
        Require(At(frame, 110, 20) == second, "Entering the next body must select its own HWND");
        Require(At(frame, 110, 19) == null, "The card header cannot select a target");
        Require(At(frame, 90, 20) == null, "The body right edge is outside its hit region");
        Require(At(frame, 200, 20) == null, "Leaving the popup clears the match");

        frame.Items = new[] { first, Card(40, 103) };
        Require(At(frame, 51, 20) == null, "An overlapping native card is ambiguous");
        frame.Items = new[] { Card(0, 0) };
        Require(At(frame, 10, 20) == null, "An unresolved card cannot select a target");
        var hoverOnly = Card(0, 103, canInvoke: false);
        frame.Items = new[] { hoverOnly, second };
        Require(At(frame, 10, 20) == hoverOnly && At(frame, 10, 20, true) == null,
            "A uniquely identified window without an Invoke pattern is hoverable and leaves right-click to Windows");
        Require(At(frame, 110, 20, true) == second, "The independent invokable card retains right-click");
        frame.Items = new[] { Card(0, 0), second, Card(200, 0) };
        frame.Bounds = new Rect(0, 0, 300, 100);
        Require(At(frame, 10, 20) == null && At(frame, 210, 20, true) == null && At(frame, 110, 20, true) == second,
            "Unresolved neighbors retain their geometry while the unique middle card can focus");

        var hover = new PreviewTester.HoverSnapshot(frame, second);
        var focus = new PreviewTester.FocusRequest(hover, new IntPtr(5), 2, 9);
        Require(focus.Window == second.Window && focus.Owner == 123 && focus.Popup == frame.Popup &&
            focus.Body == second.Card.Body && focus.Outer == second.Card.Outer && focus.Revision == 7,
            "The handoff must preserve the exact native card identity and geometry");
        Require(focus.Sequence == 2 && focus.InteractionVersion == 9 && focus.OriginalForeground == new IntPtr(5),
            "The handoff must preserve distinct click and cancellation sequences");
        VerifyRightClickEligibility();
        VerifyReaderDemand();
        VerifyBatchedReader();
        VerifyCandidateProcessLifetime();
        VerifyInputSiteTransition();
        Console.WriteLine("Native thumbnail reader contract checks passed.");
    }
}
