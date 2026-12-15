using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

internal sealed class PreviewTester : IDisposable
{
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
    const uint RootAncestor = 2;
    static readonly uint OwnProcess = GetCurrentProcessId();

    internal sealed class Match
    {
        public PreviewCard Card;
        public IntPtr Window;
        public uint Owner, Thread;
        public long Started;
        public string AppKey;
        public bool RequiresAdministrator;
    }
    internal sealed class HoverSnapshot
    {
        internal IntPtr Window { get; private set; }
        internal IntPtr Popup { get; private set; }
        internal IntPtr InputSite { get; private set; }
        internal Rect Body { get; private set; }
        internal Rect Outer { get; private set; }
        internal uint Owner { get; private set; }
        internal uint Thread { get; private set; }
        internal long Started { get; private set; }
        internal long Revision { get; private set; }

        internal HoverSnapshot(Frame frame, Match match)
        {
            Window=match.Window; Popup=frame.Popup; Body=match.Card.Body; Outer=match.Card.Outer;
            InputSite=match.Card.Context.Site;
            Owner=match.Owner; Thread=match.Thread; Started=match.Started; Revision=frame.Generation;
        }
    }

    internal sealed class FocusRequest
    {
        internal IntPtr Window { get { return Hover.Window; } }
        internal IntPtr Popup { get { return Hover.Popup; } }
        internal Rect Body { get { return Hover.Body; } }
        internal Rect Outer { get { return Hover.Outer; } }
        internal uint Owner { get { return Hover.Owner; } }
        internal long Revision { get { return Hover.Revision; } }
        internal IntPtr OriginalForeground { get; private set; }
        internal long Sequence { get; private set; }
        internal long InteractionVersion { get; private set; }
        internal HoverSnapshot Hover { get; private set; }
        internal IntPtr PopupRoot { get; private set; }
        internal IntPtr TaskbarRoot { get; private set; }
        internal volatile bool CardDispatching;
        internal volatile bool CardInvoked;

        internal FocusRequest(HoverSnapshot hover, IntPtr original, long sequence, long interaction,
            IntPtr popupRoot = default(IntPtr), IntPtr taskbarRoot = default(IntPtr))
        {
            Hover=hover; OriginalForeground=original; Sequence=sequence; InteractionVersion=interaction;
            PopupRoot=popupRoot; TaskbarRoot=taskbarRoot;
        }
    }
    internal sealed class FocusResult
    {
        internal long Sequence { get; private set; }
        internal string Reason { get; private set; }
        internal bool Succeeded { get { return Reason=="focused-in-place" || Reason=="already-focused-in-place"; } }

        internal FocusResult(long sequence, string reason)
        { Sequence=sequence; Reason=reason; }
    }
    internal sealed class Frame
    {
        public IntPtr Popup; public Rect Bounds;
        public long Stamp; public int Generation; public Match[] Items;
    }
    sealed class Press { public Match Pick; public Frame Frame; public IntPtr Original; public uint ReleaseTime;
        public NativeTaskbar.Pixel ReleasePoint; public int Sequence, PointerLeft, Trial; public long Released;
        public uint LastPointerTime;
        public volatile bool Cancelled;
        public bool Replay;
        public FocusRequest Request; }
    const int RightClickConsumer=1, CardLookupConsumer=2;
    readonly NativeTaskbar.MouseProc mouse, keyboard;
    readonly NativeTaskbar.WinEvent shellEvent;
    IntPtr hook,keyHook,events;
    readonly object wakeGate=new object();
    readonly AutoResetEvent wake;
    bool wakeClosed;
    readonly ConcurrentQueue<string> history=new ConcurrentQueue<string>();
    volatile Frame frame;
    volatile Press held;
    volatile Press active;
    volatile bool stopping;
    volatile int consumers;
    int readerEpoch;
    volatile bool administratorActive;
    readonly bool integrated;
    readonly Action<Action> prepareOnUi;
    readonly Func<string, bool> appExcluded;
    volatile FocusRequest lastFocus;
    volatile FocusResult lastFocusResult;
    IntPtr handoffPreviewWindow;
    internal IntPtr HandoffPreviewWindow
    {
        get { return Interlocked.CompareExchange(ref handoffPreviewWindow,IntPtr.Zero,IntPtr.Zero); }
        set { Interlocked.Exchange(ref handoffPreviewWindow,value); }
    }
    internal bool RightClickEnabled { get { return (consumers & RightClickConsumer)!=0; } }
    internal bool ReaderActive { get { return consumers!=0; } }
    // The owning UI thread configures demand and handles the input hooks.
    internal void SetConsumers(bool rightClick, bool cardLookup)
    {
        int next=(rightClick ? RightClickConsumer : 0) | (cardLookup ? CardLookupConsumer : 0);
        lock(wakeGate)
        {
            int previous=consumers;
            if(stopping || next==previous) return;
            consumers=next;
            if((previous==0)!=(next==0))
            {
                Interlocked.Increment(ref readerEpoch);
                Interlocked.Increment(ref generation);
                frame=null;
            }
            if(next==0 || ((previous & CardLookupConsumer)!=0 && !cardLookup))
                Interlocked.Increment(ref inputSequence);
            if((previous & RightClickConsumer)!=0 && !rightClick)
            {
                // Keep only enough of a suppressed down packet to consume its up.
                var press=held;
                if(press!=null) press.Cancelled=true;
                var click=active;
                active=null;
                lastFocus=null;
                lastFocusResult=click==null ? null : new FocusResult(click.Request.Sequence,"interaction-disabled");
            }
            if(!wakeClosed) wake.Set();
        }
    }
    internal bool AdministratorActive { set { administratorActive=value; } }
    internal bool RightClickOwned { get { return held!=null || active!=null; } }
    internal long InteractionVersion { get { return Volatile.Read(ref inputSequence); } }
    internal Rect TaskbarBounds { get { return NativeTaskbar.Bounds(bar); } }
    internal bool TaskbarIsCurrent()
    {
        return NativeTaskbar.FindWindow("Shell_TrayWnd",null)==bar && NativeTaskbar.Owner(bar)==shell &&
            TaskbarSelect.NativeProcessIdentity.Started(shell)==shellStarted;
    }
    internal FocusRequest PendingFocus { get { var click=active; return RightClickEnabled && click!=null ? click.Request : null; } }
    internal FocusRequest HeldFocus { get {
        var press=held;
        return RightClickEnabled && press!=null && !press.Cancelled && press.Request.InteractionVersion==InteractionVersion ? press.Request : null;
    } }
    internal FocusRequest LastFocus { get { return lastFocus; } }
    internal FocusResult LastFocusResult { get { return lastFocusResult; } }
    internal long FocusVersion { get { var receipt=lastFocus; return receipt==null ? 0 : receipt.Sequence; } }
    internal IntPtr LastFocusedWindow { get { var receipt=lastFocus; return receipt==null ? IntPtr.Zero : receipt.Window; } }
    int generation,inputSequence,trial;
    Thread reader;
    readonly IntPtr bar;
    readonly uint shell;
    readonly long shellStarted;
#if SCOPED_QA_REPLAY
    const ulong ReplayTag=0x54425352;
    readonly IntPtr replayTarget;
    readonly string replayCaption,replayApp;
    readonly uint replayPid;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window,System.Text.StringBuilder text,int capacity);
#endif
    internal volatile string Last="Waiting for a right-click";
    internal volatile string Mapping="Hover an app on the main Windows taskbar";
    internal static long Now {get{return Stopwatch.GetTimestamp();}}
    static double Age(long stamp){return (Now-stamp)*1000.0/Stopwatch.Frequency;}

    IntPtr VerifiedShellRoot(IntPtr window)
    {
        if(window==IntPtr.Zero || NativeTaskbar.Owner(window)!=shell) return IntPtr.Zero;
        IntPtr root=GetAncestor(window,RootAncestor);
        return root!=IntPtr.Zero && NativeTaskbar.Owner(root)==shell ? root : IntPtr.Zero;
    }

    internal bool IsShellFocusTransition(FocusRequest request, IntPtr foreground)
    {
        var click=active;
        if(!RightClickEnabled || foreground==IntPtr.Zero || click==null || click.Request!=request ||
            (!request.CardDispatching && !request.CardInvoked) ||
            request.InteractionVersion!=InteractionVersion || NativeTaskbar.Owner(foreground)!=shell)
            return false;
        return ((foreground==bar || foreground==request.TaskbarRoot) &&
                NativeTaskbar.FindWindow("Shell_TrayWnd",null)==bar &&
                request.TaskbarRoot!=IntPtr.Zero && VerifiedShellRoot(bar)==request.TaskbarRoot) ||
               ((foreground==request.Popup || foreground==request.PopupRoot ||
                 (foreground==request.Hover.InputSite && NativeTaskbar.IsChild(request.Popup,foreground))) &&
                NativeTaskbar.PopupClass(request.Popup) &&
                request.PopupRoot!=IntPtr.Zero && VerifiedShellRoot(request.Popup)==request.PopupRoot);
    }
    internal PreviewTester(bool integrated=false, Action<Action> prepareOnUi=null, Func<string, bool> appExcluded=null)
    {
        this.integrated=integrated;
        consumers=integrated ? 0 : RightClickConsumer | CardLookupConsumer;
        this.prepareOnUi=prepareOnUi;
        this.appExcluded=appExcluded;
        mouse=Mouse; keyboard=Keyboard; shellEvent=OnShellEvent;
        bar=NativeTaskbar.FindWindow("Shell_TrayWnd",null);
        if(!TaskbarSelect.TaskManagerShellIdentity.ReadTaskbar(bar,out shell,out shellStarted,requireVisible:false))
            throw new InvalidOperationException("Main taskbar unavailable");
#if SCOPED_QA_REPLAY
        long handle;
        replayApp=Environment.GetEnvironmentVariable("TASKBARSELECT_QA_APP");
        if(!Int64.TryParse(Environment.GetEnvironmentVariable("TASKBARSELECT_QA_TARGET"),out handle) || handle<=0 ||
            (!IsApp(replayApp,"EpicGamesLauncher") && !IsApp(replayApp,"chrome") && !IsApp(replayApp,"explorer")))
            throw new InvalidOperationException("Scoped QA replay requires a target window and supported app");
        replayTarget=new IntPtr(handle);
        replayPid=NativeTaskbar.Owner(replayTarget);
        if(!ReplayProcessMatches()) throw new InvalidOperationException("Scoped QA target process did not match");
        var title=new System.Text.StringBuilder(1025);
        if(GetWindowText(replayTarget,title,title.Capacity)<=0 || !WindowCatalog.ValidCaption(title.ToString()))
            throw new InvalidOperationException("Scoped QA target caption was unavailable");
        replayCaption=title.ToString();
        var expectedCaption=Environment.GetEnvironmentVariable("TASKBARSELECT_QA_CAPTION");
        if(expectedCaption!=null && !String.Equals(replayCaption,expectedCaption,StringComparison.Ordinal))
            throw new InvalidOperationException("Scoped QA target caption did not match");
        Trace("event=scoped-qa-replay target="+handle);
#endif
        wake=new AutoResetEvent(false);
    }
    internal void Start()
    {
        events=NativeTaskbar.SetWinEventHook(0x8001,0x8003,IntPtr.Zero,shellEvent,shell,0,0);
        var module=NativeTaskbar.GetModuleHandle(null);
        hook=NativeTaskbar.SetWindowsHookEx(14,mouse,module,0);
        keyHook=NativeTaskbar.SetWindowsHookEx(13,keyboard,module,0);
        if(hook==IntPtr.Zero || keyHook==IntPtr.Zero || events==IntPtr.Zero)
        {Dispose();throw new InvalidOperationException("Could not start the taskbar input listeners");}
        var worker=new Thread(ReadLoop){IsBackground=true,Name="Shell thumbnail reader"};
        worker.SetApartmentState(ApartmentState.MTA);worker.Start();reader=worker;
    }
    void OnShellEvent(IntPtr h,uint evt,IntPtr window,int obj,int child,uint thread,uint ticks)
    {
        if(stopping || !ReaderActive || window==IntPtr.Zero || obj!=0 || child!=0) return;
        var old=frame;
        if((old!=null && old.Popup==window) || NativeTaskbar.PopupClass(window))
        { Interlocked.Increment(ref generation);SignalReader(); }
    }
    void SignalReader()
    { lock(wakeGate) { if(!wakeClosed) wake.Set(); } }
    void CloseReaderWake()
    {
        lock(wakeGate) {
            if(wakeClosed) return;
            wakeClosed=true;
            wake.Dispose();
        }
    }
    void ReadLoop()
    {
        try { ReadUntilStopped(); }
        finally {
            try { ShellCards.CloseThreadCache(); }
            finally { CloseReaderWake(); }
        }
    }
    void ReadUntilStopped()
    {
        Frame previous=null;long resolved=0;
        int epoch=Volatile.Read(ref readerEpoch), version=0;
        // Enumeration is synchronous on this reader. Keep one cancellation
        // callback for its lifetime, including idle and cached-frame polls.
        Func<bool> current=delegate {
            return !stopping && ReaderActive && epoch==Volatile.Read(ref readerEpoch) &&
                version==Volatile.Read(ref generation);
        };
        WindowCatalog.WindowScan scan=WindowCatalog.ScanWindows;
        bool usedShellCache=false;
        while(!stopping)
        {
            int currentEpoch=Volatile.Read(ref readerEpoch);
            if(currentEpoch!=epoch)
            {
                previous=null;resolved=0;epoch=currentEpoch;
                if(usedShellCache) { ShellCards.CloseThreadCache();usedShellCache=false; }
            }
            if(!ReaderActive) { wake.WaitOne();continue; }
            version=Volatile.Read(ref generation);
            int delay=60;
            try
            {
                NativeTaskbar.Pixel p;
                if(!NativeTaskbar.GetCursorPos(out p) || NativeTaskbar.Owner(bar)!=shell) {frame=null;wake.WaitOne(80);continue;}
                var barRect=NativeTaskbar.Bounds(bar);
                bool overBar=NativeTaskbar.Inside(barRect,p) && NativeTaskbar.OnWindow(bar,p);
                var host=NativeTaskbar.Popup(bar,shell,p);
                if(host==IntPtr.Zero)
                {
                    frame=null;previous=null;resolved=0;
                    Mapping="Hover an app on the main Windows taskbar";
                }
                else if(overBar || NativeTaskbar.OnWindow(host,p) || (previous!=null && previous.Popup==host))
                {
                    delay=18;
                    if(!ReaderActive || epoch!=Volatile.Read(ref readerEpoch)) continue;
                    var box=NativeTaskbar.Bounds(host);
                    long started=Now;
                    usedShellCache=true;
                    var cards=ShellCards.Read(host);
                    if(!ReaderActive || epoch!=Volatile.Read(ref readerEpoch)) continue;
                    if(cards==null || cards.Length==0 || cards.Length>64 ||
                        TaskbarSelect.NativeProcessIdentity.Started(shell)!=shellStarted ||
                        !NativeTaskbar.Near(box,NativeTaskbar.Bounds(host)) ||
                        !NativeTaskbar.IsWindowVisible(host) || Volatile.Read(ref generation)!=version)
                    {
                        frame=null;
                        const string waiting="Waiting for a usable Windows thumbnail";
                        if(Mapping!=waiting)
                        {
                            Mapping=waiting;
                            Trace(cards==null || cards.Length==0 ? "event=popup-no-cards" : "event=popup-changing");
                        }
                        wake.WaitOne(delay);continue;
                    }
                    var map=new Frame{Popup=host,Bounds=box,Items=new Match[cards.Length],Generation=version,Stamp=started};
                    bool reuse=previous!=null && previous.Popup==host && previous.Generation==version &&
                        previous.Items.Length==cards.Length && Age(resolved)<600;
                    if(reuse) for(int i=0;i<cards.Length;i++)
                        if(cards[i].Caption!=previous.Items[i].Card.Caption || cards[i].CanInvoke!=previous.Items[i].Card.CanInvoke ||
                            cards[i].Body.IsEmpty!=previous.Items[i].Card.Body.IsEmpty || !NativeTaskbar.Near(cards[i].Outer,previous.Items[i].Card.Outer))
                        {reuse=false;break;}
                    int matches=ReadMatches(map,cards,reuse ? previous : null,current,scan);
                    if(matches<0) continue;
                    if(!reuse) resolved=Now;
                    if(NativeTaskbar.Near(box,NativeTaskbar.Bounds(host)))
                    {
                        var status="Matched "+matches+" of "+cards.Length+" previews";
                        lock(wakeGate)
                        {
                            if(!stopping && ReaderActive && epoch==readerEpoch && version==Volatile.Read(ref generation))
                            {
                                if(previous==null || previous.Generation!=version || previous.Popup!=host || Mapping!=status)
                                    Trace("event=popup mapped="+matches+" cards="+cards.Length);
                                previous=map;frame=map;Mapping=status;
                            }
                        }
                    }
                    delay=matches>0?36:24;
                }
                else frame=null;
                if(overBar && host==IntPtr.Zero) delay=12;
            }
            catch(Exception ex)
            {frame=null;Mapping="Waiting for Windows to expose the previews"; if(lastReadError!=ex.GetType().Name)
              {lastReadError=ex.GetType().Name;Trace("reader="+lastReadError);}delay=45;}
            wake.WaitOne(delay);
        }
    }
    string lastReadError;
    static bool UsableCard(PreviewCard card, Rect bounds)
    {
        return !card.Body.IsEmpty && !String.IsNullOrEmpty(card.Caption) &&
            bounds.Contains(card.Outer) && card.Outer.Contains(card.Body);
    }

    // A cancelled frame is discarded by the reader. A failed enumeration
    // retains only card geometry so hits on unresolved cards stay unowned.
    internal int ReadMatches(Frame map, PreviewCard[] cards, Frame cached, Func<bool> current, WindowCatalog.WindowScan scan)
    {
        WindowCatalog.CaptionBatch query=null;
        if(cached==null)
        {
            query=new WindowCatalog.CaptionBatch();
            foreach(var card in cards)
                if(UsableCard(card,map.Bounds)) query.Request(card.Caption);
            if(!query.Scan(scan,current)) query=null;
        }

        int matches=0;
        for(int i=0;i<cards.Length;i++)
        {
            if(!current()) return -1;
            var card=cards[i];
            var match=map.Items[i]=new Match{Card=card};
            if(!UsableCard(card,map.Bounds)) continue;
            if(cached!=null) ReuseMatch(match,cached.Items[i]);
            else if(query!=null) ReadIdentity(match,query.Resolve(card.Caption));
            if(match.Window!=IntPtr.Zero) matches++;
        }
        return current() ? matches : -1;
    }

    static void ReuseMatch(Match match, Match cached)
    {
        uint owner;
        if(cached.Window==IntPtr.Zero || NativeTaskbar.GetWindowThreadProcessId(cached.Window,out owner)!=cached.Thread ||
            owner!=cached.Owner) return;
        match.Window=cached.Window;
        match.Owner=cached.Owner;
        match.Thread=cached.Thread;
        match.Started=cached.Started;
        match.AppKey=cached.AppKey;
        match.RequiresAdministrator=cached.RequiresAdministrator;
    }

    void ReadIdentity(Match match, WindowCatalog.Candidate candidate)
    {
        if(candidate==null) return;
        match.Window=candidate.Window;
        match.Owner=candidate.Process;
        match.Thread=candidate.Thread;
        match.Started=candidate.Started;
        // App identity and token reads belong on the reader, before it publishes the first frame.
        if(!integrated || !SupportsWindow(candidate.Process,candidate.Window)) return;
        var app=TaskbarSelect.AppCatalog.ForWindow(candidate.Window);
        if(app==null) return;
        match.RequiresAdministrator=TaskbarSelect.NativeProcessIdentity.RequiresAdministrator(candidate.Process);
        uint currentOwner;
        if(TaskbarSelect.NativeProcessIdentity.Started(candidate.Process)==candidate.Started &&
            NativeTaskbar.GetWindowThreadProcessId(candidate.Window,out currentOwner)==candidate.Thread && currentOwner==candidate.Process)
            match.AppKey=app.Key;
    }

    internal static bool SupportsWindow(uint process, IntPtr window)
    {
        return process!=OwnProcess || TaskbarSelect.SettingsForm.IsSettingsWindow(window);
    }

    internal static bool EligibleForIntegration(Match match, Func<string,bool> excluded, bool administratorActive)
    {
        return match!=null && !String.IsNullOrWhiteSpace(match.AppKey) && SupportsWindow(match.Owner,match.Window) &&
            !(administratorActive && match.RequiresAdministrator) && excluded!=null && !excluded(match.AppKey);
    }

    bool Eligible(Match match)
    { return match!=null && (!integrated || EligibleForIntegration(match,appExcluded,administratorActive)); }

    static bool TargetIsCurrent(Match match)
    {
        uint owner;
        return match.Owner!=0 && match.Thread!=0 && NativeTaskbar.IsWindowVisible(match.Window) &&
            NativeTaskbar.GetWindowThreadProcessId(match.Window,out owner)==match.Thread && owner==match.Owner;
    }
    internal static Match Pick(Frame f, NativeTaskbar.Pixel p, bool requireInvoke = false)
    {
        if(f==null || !NativeTaskbar.Inside(f.Bounds,p)) return null;
        Match found=null;
        foreach(var m in f.Items)
        {
            if(!NativeTaskbar.Inside(m.Card.Outer,p)) continue;
            if(found!=null || m.Window==IntPtr.Zero || (requireInvoke && !m.Card.CanInvoke) || m.Card.Body.IsEmpty ||
                !m.Card.Outer.Contains(m.Card.Body) || !NativeTaskbar.Inside(m.Card.Body,p)) return null;
            found=m;
        }
        return found;
    }
    bool Available(Frame f,NativeTaskbar.Pixel p)
    {
        return f!=null && f.Generation==Volatile.Read(ref generation) && Age(f.Stamp)<=250 &&
            NativeTaskbar.Owner(bar)==shell && NativeTaskbar.Owner(f.Popup)==shell &&
            NativeTaskbar.IsWindowVisible(f.Popup) && NativeTaskbar.Near(f.Bounds,NativeTaskbar.Bounds(f.Popup)) &&
            !NativeTaskbar.Inside(NativeTaskbar.Bounds(bar),p) && NativeTaskbar.OnWindow(f.Popup,p);
    }
    internal HoverSnapshot GetHover()
    {
        NativeTaskbar.Pixel p;
        return !stopping && RightClickEnabled && NativeTaskbar.GetCursorPos(out p) ? HitCard(p) : null;
    }

    internal HoverSnapshot CardAt(NativeTaskbar.Pixel p)
    { return (consumers & CardLookupConsumer)!=0 ? HitCard(p) : null; }

    HoverSnapshot HitCard(NativeTaskbar.Pixel p)
    {
        var f=frame;
        if(stopping || !Available(f,p) ||
            NativeTaskbar.Owner(f.Popup)!=shell)
            return null;
        var match=Pick(f,p);
        if(!Eligible(match) || !TargetIsCurrent(match) || f.Generation!=Volatile.Read(ref generation))
            return null;
        return new HoverSnapshot(f,match);
    }

    bool SameCard(Press press,NativeTaskbar.Pixel p)
    {
        var f=frame;
        return Available(f,p) && CardMatches(f,press,p);
    }
    static bool CardMatches(Frame f,Press press,NativeTaskbar.Pixel p)
    {
        if(f.Popup!=press.Frame.Popup || f.Generation!=press.Frame.Generation) return false;
        var m=Pick(f,p,true);return m!=null && m.Window==press.Pick.Window && m.Card.Caption==press.Pick.Card.Caption &&
            NativeTaskbar.Near(m.Card.Outer,press.Pick.Card.Outer);
    }
    bool RecoveryPointerAllowed(Press press,NativeTaskbar.Pixel p)
    {
        const int jitterPixels=8;
        if(!NativeTaskbar.Inside(press.Pick.Card.Body,p) ||
            Math.Abs((long)p.X-press.ReleasePoint.X)>jitterPixels || Math.Abs((long)p.Y-press.ReleasePoint.Y)>jitterPixels)
            return false;
        var f=frame;
        // Invoking the original card can dismiss its popup. If a live card is
        // under the pointer, it must still be the original card.
        return !Available(f,p) || CardMatches(f,press,p);
    }
    void ObserveInput()
    {
        Interlocked.Increment(ref inputSequence);
        var press=held;
        if(press!=null) press.Cancelled=true;
    }
    IntPtr Keyboard(int code,IntPtr message,IntPtr data)
    {
        // KBDLLHOOKSTRUCT.flags follows two DWORDs. Do not read the key or scan code.
        if(code==0 && ReaderActive && (Marshal.ReadInt32(data,8)&0x12)==0) ObserveInput();
        return NativeTaskbar.CallNextHookEx(IntPtr.Zero,code,message,data);
    }
#if SCOPED_QA_REPLAY
    static bool IsApp(string app,string expected)
    { return String.Equals(app,expected,StringComparison.OrdinalIgnoreCase); }
    bool ReplayProcessMatches()
    {
        if(replayPid==0 || NativeTaskbar.Owner(replayTarget)!=replayPid) return false;
        try
        {
            using(var process=Process.GetProcessById(checked((int)replayPid)))
                return IsApp(process.ProcessName,replayApp) && NativeTaskbar.Owner(replayTarget)==replayPid;
        }
        catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
    }
    bool ReplayCard(Match match)
    {
        return match.Window==replayTarget && NativeTaskbar.Owner(match.Window)==replayPid &&
            String.Equals(match.Card.Caption,replayCaption,StringComparison.Ordinal);
    }
#endif
    string TrialDetails(Press click)
    {
        return " target="+click.Pick.Window.ToInt64()+" trial="+click.Trial+
            " input="+(click.Replay?"qa-replay":"physical");
    }
    IntPtr Mouse(int code,IntPtr message,IntPtr data)
    {
        int type=message.ToInt32();
        var press=held;
        if(code!=0 || (!ReaderActive && (type!=0x205 || press==null)) ||
            (type==0x200 && (press==null || press.Cancelled) && active==null))
            return NativeTaskbar.CallNextHookEx(IntPtr.Zero,code,message,data);
        var packet=(NativeTaskbar.MousePacket)Marshal.PtrToStructure(data,typeof(NativeTaskbar.MousePacket));
        bool replay=false;
        if((packet.Flags&3)!=0)
        {
#if SCOPED_QA_REPLAY
            replay=(packet.Flags&3)==1 && packet.Extra.ToUInt64()==ReplayTag && (type==0x204 || type==0x205);
#endif
            if(!replay) return NativeTaskbar.CallNextHookEx(IntPtr.Zero,code,message,data);
        }
        if(type==0x200)
        {
            if(press!=null && !press.Cancelled && !SameCard(press,packet.Position)) press.Cancelled=true;
            var click=active;
            if(click!=null)
            {
                if(!RecoveryPointerAllowed(click,packet.Position)) Volatile.Write(ref click.PointerLeft,1);
                Volatile.Write(ref click.LastPointerTime,packet.Time);
            }
        }
        else if(type==0x205 && held!=null && held.Replay==replay)
        {
            var click=held;held=null;
            if(stopping || !RightClickEnabled || click.Cancelled || !Eligible(click.Pick) ||
                !SameCard(click,packet.Position) || !NativeTaskbar.ClearGesture())
            {
                lastFocusResult=new FocusResult(click.Request.Sequence,"release-canceled");
                Last="Click canceled before release";Trace("result=release-canceled"+TrialDetails(click));
            }
            else
            {
                click.Sequence=Volatile.Read(ref inputSequence);
                click.ReleaseTime=packet.Time;
                click.ReleasePoint=packet.Position;click.Released=Now;
                active=click;
                Action activate=delegate{
                    if(active!=click || !RightClickEnabled) return;
                    if(!stopping && ThreadPool.QueueUserWorkItem(delegate{Activate(click);})) return;
                    lastFocusResult=new FocusResult(click.Request.Sequence,stopping ? "stopped" : "focus-worker-unavailable");
                    active=null;
                };
                if(prepareOnUi!=null && HandoffPreviewWindow==click.Pick.Window) prepareOnUi(activate);
                else activate();
            }
            return new IntPtr(1);
        }
        else if(type==0x204)
        {
            ObserveInput();
            var f=frame;
            if(!stopping && RightClickEnabled && held==null && active==null && Available(f,packet.Position) && NativeTaskbar.ClearGesture())
            {
                var pick=Pick(f,packet.Position,true);
#if SCOPED_QA_REPLAY
                if(replay && (pick==null || !ReplayCard(pick)))
                    return NativeTaskbar.CallNextHookEx(IntPtr.Zero,code,message,data);
#endif
                if(Eligible(pick) && TargetIsCurrent(pick))
                {
                    press=new Press{Frame=f,Pick=pick,Original=NativeTaskbar.GetForegroundWindow(),
                        Trial=Interlocked.Increment(ref trial),Replay=replay};
                    press.Request=new FocusRequest(new HoverSnapshot(f,pick),press.Original,press.Trial,InteractionVersion,
                        VerifiedShellRoot(f.Popup),VerifiedShellRoot(bar));
                    held=press;
                    Trace("event=owned"+TrialDetails(held));SignalReader();return new IntPtr(1);
                }
                Last="Windows handled this click";Trace("event=unmatched-preview");
            }
        }
        else if(!replay && type>=0x201 && type<=0x20e) ObserveInput();
        return NativeTaskbar.CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    void Activate(Press c)
    {
        string result="focus-error";
        try
        {
            string details=TrialDetails(c);
            Func<bool> fresh=delegate{
                return !stopping && RightClickEnabled && active==c && Age(c.Released)<=750 &&
                    Volatile.Read(ref inputSequence)==c.Sequence && Eligible(c.Pick);
            };
            if(!fresh()) { result="focus-context-changed";return; }
            Func<bool> context=delegate{
                if(!fresh()) return false;
                uint last=NativeTaskbar.InputTime();
                if(last==0) return false;
                if(unchecked((int)(last-c.ReleaseTime))<=0) return fresh();
                NativeTaskbar.Pixel p;
                return NativeTaskbar.GetCursorPos(out p) &&
                    (p.X!=c.ReleasePoint.X || p.Y!=c.ReleasePoint.Y || last==Volatile.Read(ref c.LastPointerTime)) &&
                    (SameCard(c,p) || NativeTaskbar.GetForegroundWindow()==c.Pick.Window) && fresh();
            };
            Func<bool> recoveryContext=delegate{
                if(!fresh() || Volatile.Read(ref c.PointerLeft)!=0) return false;
                NativeTaskbar.Pixel p;
                if(!NativeTaskbar.GetCursorPos(out p) || !RecoveryPointerAllowed(c,p) ||
                    !NativeTaskbar.ClearGesture()) return false;
                uint last=NativeTaskbar.InputTime();
                return last!=0 && (unchecked((int)(last-c.ReleaseTime))<=0 || last==Volatile.Read(ref c.LastPointerTime)) &&
                    Volatile.Read(ref c.PointerLeft)==0 && fresh();
            };
            Func<bool> valid=delegate{
#if SCOPED_QA_REPLAY
                if(c.Replay && (!ReplayCard(c.Pick) || !ReplayProcessMatches())) return false;
#endif
                return Eligible(c.Pick) && TaskbarSelect.NativeProcessIdentity.Started(c.Pick.Owner)==c.Pick.Started &&
                    WindowCatalog.IsSame(c.Pick.Window,c.Pick.Card.Caption);
            };
            Func<bool> canInvoke=delegate{
                NativeTaskbar.Pixel p; return context() && NativeTaskbar.GetForegroundWindow()==c.Original &&
                    NativeTaskbar.GetCursorPos(out p) && SameCard(c,p) && NativeTaskbar.ClearGesture() && valid();
            };
            Func<bool> invoke=delegate{
                if(!canInvoke()) return false;
                try {
                    bool invoked=ShellCards.Invoke(c.Frame.Popup,c.Pick.Card,delegate{
                        if(!canInvoke()) return false;
                        c.Request.CardDispatching=true;
                        return true;
                    });
                    c.Request.CardInvoked=invoked;
                    return invoked;
                }
                finally { c.Request.CardDispatching=false; }
            };
            result=FocusTarget.Activate(c.Pick.Window,c.Original,valid,invoke,context,
                recoveryContext,delegate(string stage){Trace("event="+stage+details);},
                foreground=>IsShellFocusTransition(c.Request,foreground));
            if(result=="focus-context-changed" && Volatile.Read(ref inputSequence)!=c.Sequence)
                result="external-input";
            Last=c.Pick.Card.Caption+" — "+result.Replace('-',' ');
            Trace("result="+result+details);
        }
        catch(Exception ex){Last="Could not verify focus";Trace("focus-error="+ex.GetType().Name+TrialDetails(c));}
        finally
        {
            lock(wakeGate) {
                if(active==c) {
                    var receipt=new FocusResult(c.Request.Sequence,result);
                    if(!stopping && receipt.Succeeded) lastFocus=c.Request;
                    lastFocusResult=receipt;
                }
            }
            try { ShellCards.CloseThreadCache(); }
            finally {
                lock(wakeGate) {
                    if(active==c) active=null;
                }
            }
        }
    }
    void Trace(string line)
    {
        if(integrated) return;
        history.Enqueue(line);
        string discarded;
        while(history.Count>256 && history.TryDequeue(out discarded)) { }
    }

    internal void Drain(TextWriter writer)
    { string line;while(history.TryDequeue(out line))writer.WriteLine(DateTime.UtcNow.ToString("O")+" "+line); }
    public void Dispose()
    {
        if(stopping) return;
        SetConsumers(false,false);
        stopping=true;
        if(reader==null) CloseReaderWake();
        else SignalReader();
        if(hook!=IntPtr.Zero){NativeTaskbar.UnhookWindowsHookEx(hook);hook=IntPtr.Zero;}
        if(keyHook!=IntPtr.Zero){NativeTaskbar.UnhookWindowsHookEx(keyHook);keyHook=IntPtr.Zero;}
        if(events!=IntPtr.Zero){NativeTaskbar.UnhookWinEvent(events);events=IntPtr.Zero;}
        if(reader!=null) reader.Join(350);
    }
}
