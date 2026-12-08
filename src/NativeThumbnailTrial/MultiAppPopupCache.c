#define WIN32_LEAN_AND_MEAN
#define COBJMACROS
#define INITGUID
#include <windows.h>
#include <oleauto.h>
#include <uiautomationclient.h>
#include <wchar.h>

typedef struct {
    DWORD owner;
    HWND site;
    int matches;
} SiteSearch;

enum { MAX_NODES = 2048, MAX_CARDS = 128, MAX_CAPTION = 1024 };
typedef struct {
    RECT bounds;
    int parentCard;
    int card;
    int body;
    int caption;
    int header;
    int obstruction;
    int enabled;
    IUIAutomationInvokePattern *invoke;
    BSTR name;
} Node;

typedef struct {
    RECT outer;
    RECT body;
    int canInvoke;
    wchar_t caption[MAX_CAPTION];
} Card;

typedef struct {
    HWND site;
    RECT popup;
    DWORD owner;
    UINT dpi;
} Context;

typedef BOOL (CALLBACK *CanInvoke)(void);

static _Thread_local IUIAutomation *uia;
static _Thread_local IUIAutomationCacheRequest *readCache;
static _Thread_local IUIAutomationCacheRequest *invokeCache;
static DWORD Owner(HWND window) {
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    return pid;
}
static int Equal(const wchar_t *a, const wchar_t *b) {
    return a && b && wcscmp(a, b) == 0;
}
static BOOL CALLBACK FindSite(HWND window, LPARAM parameter) {
    SiteSearch *search = (SiteSearch *)parameter;
    wchar_t className[100];
    if (GetClassNameW(window, className, 100) && Owner(window) == search->owner &&
        Equal(className, L"Windows.UI.Input.InputSite.WindowClass")) {
        search->site = window;
        if (++search->matches > 1) return FALSE;
    }
    return TRUE;
}
static int Contains(RECT outer, RECT inner) {
    return inner.left < inner.right && inner.top < inner.bottom &&
        outer.left <= inner.left && outer.top <= inner.top &&
        inner.right <= outer.right && inner.bottom <= outer.bottom;
}

static int Intersects(RECT a, RECT b) {
    return a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
}

__declspec(dllexport) void CloseMultiAppPopupCache(void) {
    if (invokeCache) IUIAutomationCacheRequest_Release(invokeCache);
    if (readCache) IUIAutomationCacheRequest_Release(readCache);
    if (uia) {
        IUIAutomation_Release(uia);
        CoUninitialize();
    }
    invokeCache = NULL;
    readCache = NULL;
    uia = NULL;
}

static HRESULT PrepareCache(int invoke, IUIAutomationCacheRequest **result) {
    if (!uia) {
        HRESULT hr = CoInitializeEx(NULL, COINIT_MULTITHREADED);
        if (FAILED(hr)) return hr;
        hr = CoCreateInstance(&CLSID_CUIAutomation, NULL, CLSCTX_INPROC_SERVER,
            &IID_IUIAutomation, (void **)&uia);
        if (FAILED(hr)) {
            CoUninitialize();
            return hr;
        }
    }
    IUIAutomationCacheRequest **target = invoke ? &invokeCache : &readCache;
    if (!*target) {
        IUIAutomationCondition *raw = NULL;
        IUIAutomationCacheRequest *request = NULL;
        HRESULT hr = IUIAutomation_get_RawViewCondition(uia, &raw);
        if (SUCCEEDED(hr)) hr = IUIAutomation_CreateCacheRequest(uia, &request);
        if (SUCCEEDED(hr)) hr = IUIAutomationCacheRequest_put_TreeScope(request, TreeScope_Subtree);
        if (SUCCEEDED(hr)) hr = IUIAutomationCacheRequest_put_TreeFilter(request, raw);
        if (SUCCEEDED(hr)) hr = IUIAutomationCacheRequest_put_AutomationElementMode(request,
            invoke ? AutomationElementMode_Full : AutomationElementMode_None);
        const PROPERTYID props[] = {UIA_NamePropertyId, UIA_AutomationIdPropertyId, UIA_ClassNamePropertyId,
            UIA_BoundingRectanglePropertyId, UIA_ProcessIdPropertyId, UIA_ControlTypePropertyId,
            UIA_IsOffscreenPropertyId, UIA_IsEnabledPropertyId, UIA_IsInvokePatternAvailablePropertyId};
        for (size_t i = 0; SUCCEEDED(hr) && i < sizeof(props)/sizeof(props[0]); i++)
            hr = IUIAutomationCacheRequest_AddProperty(request, props[i]);
        if (SUCCEEDED(hr)) hr = IUIAutomationCacheRequest_AddPattern(request, UIA_InvokePatternId);
        if (raw) IUIAutomationCondition_Release(raw);
        if (FAILED(hr)) {
            if (request) IUIAutomationCacheRequest_Release(request);
            CloseMultiAppPopupCache();
            return hr;
        }
        *target = request;
    }
    *result = *target;
    return S_OK;
}

static int PopupContext(HWND popup, Context *context) {
    context->owner = Owner(GetShellWindow());
    wchar_t kind[100];
    if (!context->owner || Owner(popup) != context->owner || !IsWindowVisible(popup) ||
        !GetWindowRect(popup, &context->popup) || !Contains(context->popup, context->popup) ||
        !GetClassNameW(popup, kind, 100) || !Equal(kind, L"XamlExplorerHostIslandWindow"))
        return 0;
    SiteSearch search = { .owner = context->owner };
    EnumChildWindows(popup, FindSite, (LPARAM)&search);
    context->site = search.site;
    context->dpi = GetDpiForWindow(popup);
    return search.matches == 1 && context->dpi != 0;
}

static int SameContext(HWND popup, const Context *before) {
    Context after;
    return PopupContext(popup, &after) && after.owner == before->owner &&
        after.site == before->site && after.dpi == before->dpi && EqualRect(&after.popup, &before->popup);
}

static IUIAutomationInvokePattern *CachedInvokePattern(IUIAutomationElement *element) {
    VARIANT available;
    VariantInit(&available);
    HRESULT hr = IUIAutomationElement_GetCachedPropertyValueEx(element,
        UIA_IsInvokePatternAvailablePropertyId, TRUE, &available);
    int unavailable = SUCCEEDED(hr) && available.vt == VT_BOOL && available.boolVal == VARIANT_FALSE;
    VariantClear(&available);
    if (unavailable) return NULL;
    // Some Explorer providers omit the availability property. Require the actual
    // cached pattern before claiming a click, even when the property says true.
    IUIAutomationInvokePattern *pattern = NULL;
    hr = IUIAutomationElement_GetCachedPatternAs(element, UIA_InvokePatternId,
        &IID_IUIAutomationInvokePattern, (void **)&pattern);
    if (FAILED(hr)) {
        if (pattern) IUIAutomationInvokePattern_Release(pattern);
        return NULL;
    }
    return pattern;
}

static int Visit(IUIAutomationElement *e, const Context *context, Node *nodes, int *count,
    int depth, int *visited, int parentCard) {
    if (depth > 48 || ++*visited > MAX_NODES) return 0;
    int process = 0;
    BOOL hidden = TRUE;
    RECT r;
    if (SUCCEEDED(IUIAutomationElement_get_CachedProcessId(e, &process)) && (DWORD)process == context->owner &&
        SUCCEEDED(IUIAutomationElement_get_CachedIsOffscreen(e, &hidden)) &&
        SUCCEEDED(IUIAutomationElement_get_CachedBoundingRectangle(e, &r)) &&
        Contains(r, r) && Intersects(context->popup, r)) {
        BSTR cls = NULL, id = NULL;
        CONTROLTYPEID type = 0;
        IUIAutomationElement_get_CachedClassName(e, &cls);
        IUIAutomationElement_get_CachedAutomationId(e, &id);
        IUIAutomationElement_get_CachedControlType(e, &type);
        int card = !hidden && (Equal(cls, L"Taskbar.TaskItemThumbnailView") ||
            Equal(cls, L"TaskItemThumbnailView") ||
            (Equal(cls, L"Taskbar.TaskItemThumbnailViewAutomationPeer") && type == UIA_ListItemControlTypeId));
        int body = Equal(id, L"ThumbnailVisualHostWrapper") || Equal(id, L"ThumbnailVisualHost");
        int namedHeader = Equal(id, L"DisplayNameTextBlock");
        int header = namedHeader || Equal(id, L"CloseButton") || Equal(id, L"ThumbnailCloseButton");
        int caption = hidden ? 0 : namedHeader ? 2 : type == UIA_TextControlTypeId;
        int obstruction = !body && (type == UIA_ButtonControlTypeId || type == UIA_HyperlinkControlTypeId ||
            type == UIA_TextControlTypeId || type == UIA_ImageControlTypeId ||
            type == UIA_CheckBoxControlTypeId || type == UIA_RadioButtonControlTypeId ||
            type == UIA_EditControlTypeId || type == UIA_MenuItemControlTypeId ||
            type == UIA_MenuControlTypeId || type == UIA_CustomControlTypeId);
        SysFreeString(cls);
        SysFreeString(id);
        if (card || body || (!hidden && (obstruction || header))) {
            int index = (*count)++;
            BOOL enabled = FALSE;
            BSTR name = NULL;
            if (card || caption) IUIAutomationElement_get_CachedName(e, &name);
            if (card) IUIAutomationElement_get_CachedIsEnabled(e, &enabled);
            nodes[index] = (Node){r, parentCard, card, body ? (hidden ? 2 : 1) : 0, caption,
                !hidden && header, !hidden && (obstruction || header), enabled,
                card && enabled ? CachedInvokePattern(e) : NULL, name};
            if (card) parentCard = index;
        }
    }
    IUIAutomationElementArray *children = NULL;
    HRESULT hr = IUIAutomationElement_GetCachedChildren(e, &children);
    if (FAILED(hr)) return 0;
    if (!children) return 1;
    int length = 0, complete = 1;
    if (FAILED(IUIAutomationElementArray_get_Length(children, &length))) complete = 0;
    for (int i = 0; complete && i < length; i++) {
        IUIAutomationElement *child = NULL;
        if (FAILED(IUIAutomationElementArray_GetElement(children, i, &child)) || !child) complete = 0;
        else {
            complete = Visit(child, context, nodes, count, depth + 1, visited, parentCard);
            IUIAutomationElement_Release(child);
        }
    }
    IUIAutomationElementArray_Release(children);
    return complete;
}

static int BuildCard(const Node *nodes, int count, int index, UINT dpi, Card *card) {
    RECT outer = nodes[index].bounds;
    RECT host = {0};
    int hostReported = 0, hostValid = 0, hostAmbiguous = 0, measuredCaption = 0;
    LONG headerBottom = outer.top;
    LONG headerLimit = outer.top + (outer.bottom - outer.top) / 2;
    LONG headerFloor = outer.top + MulDiv(44, dpi, 96);
    LONG inset = max(1, MulDiv(4, dpi, 96));
    const wchar_t *caption = nodes[index].name;
    int captionKind = 1;

    for (int j = 0; j < count; j++) {
        const Node *node = &nodes[j];
        if (node->parentCard == index && node->caption == 2) captionKind = 2;
    }
    // Explorer's automation peer can describe the control in its own Name.
    // DisplayNameTextBlock is the window's title. Compare title children
    // with one another, independently of that control description.
    if (captionKind == 2) caption = NULL;
    for (int j = 0; j < count; j++) {
        const Node *node = &nodes[j];
        if (node->parentCard != index || node->card) continue;
        if (node->caption == captionKind && node->name && *node->name && Contains(outer, node->bounds) &&
            node->bounds.top < headerFloor && node->bounds.bottom <= headerLimit) {
            if (caption && *caption && !Equal(caption, node->name)) return 0;
            caption = node->name;
            measuredCaption = 1;
            headerBottom = max(headerBottom, node->bounds.bottom);
        }
        if (node->body) {
            if (node->body == 1 && Contains(outer, node->bounds)) {
                if (!hostValid || Contains(host, node->bounds)) host = node->bounds;
                else if (!Contains(node->bounds, host)) hostAmbiguous = 1;
                hostValid = 1;
            }
            hostReported = 1;
        }
    }
    // Sparse providers expose a caption and card frame with no separate preview host.
    LONG measuredHeaderBand = max(headerFloor, headerBottom);
    for (int j = 0; j < count; j++) {
        const Node *node = &nodes[j];
        if (node->parentCard == index && Contains(outer, node->bounds) &&
            node->bounds.bottom <= headerLimit &&
            (node->header || (node->obstruction && node->bounds.top < measuredHeaderBand)))
            headerBottom = max(headerBottom, node->bounds.bottom);
    }
    RECT body = hostReported ? host : outer;
    if (!caption || !*caption || wcslen(caption) >= MAX_CAPTION || hostAmbiguous ||
        !Contains(outer, body) || (!hostReported && !measuredCaption)) return 0;
    body.top = max(body.top, max(headerFloor, headerBottom)) + inset;
    body.left += inset;
    body.right -= inset;
    body.bottom -= inset;
    if (!Contains(outer, body)) return 0;
    for (int j = 0; j < count; j++) {
        if (j != index && (nodes[j].card || nodes[j].obstruction) && Intersects(body, nodes[j].bounds))
            return 0;
    }
    card->outer = outer;
    card->body = body;
    card->canInvoke = nodes[index].invoke != NULL;
    wcscpy(card->caption, caption);
    return 1;
}

static int MapCards(const Node *nodes, int count, const Context *context,
    Card *cards, int capacity, int *indices) {
    int mapped = 0;
    BOOL duplicate[MAX_CARDS] = {0};
    for (int i = 0; i < count; i++) {
        if (!nodes[i].card) continue;
        if (mapped == capacity || !nodes[i].enabled || !Contains(context->popup, nodes[i].bounds) ||
            !BuildCard(nodes, count, i, context->dpi, &cards[mapped])) return 0;
        for (int j = 0; j < mapped; j++) {
            if (Intersects(cards[j].outer, cards[mapped].outer)) return 0;
            if (Equal(cards[j].caption, cards[mapped].caption))
                duplicate[j] = duplicate[mapped] = TRUE;
        }
        indices[mapped++] = i;
    }
    // Keep ambiguous cards as occupied rectangles. The reader cannot resolve
    // them by caption, but independently identifiable neighbors still work.
    for (int j = 0; j < mapped; j++) {
        if (duplicate[j]) {
            cards[j].caption[0] = L'\0';
            cards[j].canInvoke = 0;
        }
    }
    return mapped;
}

static int Snapshot(HWND popup, Card *cards, int capacity, Context *context,
    Node *nodes, int *count, int *indices, int invoke) {
    if (!PopupContext(popup, context)) return 0;
    IUIAutomationCacheRequest *request = NULL;
    if (FAILED(PrepareCache(invoke, &request))) return 0;
    IUIAutomationElement *root = NULL;
    HRESULT hr = IUIAutomation_ElementFromHandleBuildCache(uia, context->site, request, &root);
    if (FAILED(hr) || !root) return 0;
    int visited = 0;
    int complete = Visit(root, context, nodes, count, 0, &visited, -1);
    IUIAutomationElement_Release(root);
    if (!complete || !SameContext(popup, context)) return 0;
    return MapCards(nodes, *count, context, cards, capacity, indices);
}

static void CleanNodes(Node *nodes, int count) {
    for (int i = 0; i < count; i++) {
        if (nodes[i].name) {
            SecureZeroMemory(nodes[i].name, SysStringByteLen(nodes[i].name));
            SysFreeString(nodes[i].name);
        }
        if (nodes[i].invoke) IUIAutomationInvokePattern_Release(nodes[i].invoke);
    }
}

__declspec(dllexport) void FreeMultiAppCards(Card *cards) {
    if (!cards) return;
    SecureZeroMemory(cards, MAX_CARDS * sizeof(*cards));
    HeapFree(GetProcessHeap(), 0, cards);
}

__declspec(dllexport) int ReadMultiAppCards(HWND popup, Card **result, Context *context) {
    *result = NULL;
    Card *cards = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, MAX_CARDS * sizeof(*cards));
    if (!cards) return 0;
    Node nodes[MAX_NODES];
    int count = 0, indices[MAX_CARDS];
    int mapped = Snapshot(popup, cards, MAX_CARDS, context, nodes, &count, indices, 0);
    CleanNodes(nodes, count);
    if (mapped) *result = cards;
    else FreeMultiAppCards(cards);
    return mapped;
}

static IUIAutomationInvokePattern *FindInvokePattern(const Node *nodes, const Card *cards, int mapped,
    const int *indices, const RECT *outer, const RECT *body, const wchar_t *caption) {
    for (int i = 0; i < mapped; i++) {
        if (cards[i].canInvoke && EqualRect(outer, &cards[i].outer) && EqualRect(body, &cards[i].body) &&
            Equal(caption, cards[i].caption)) return nodes[indices[i]].invoke;
    }
    return NULL;
}

__declspec(dllexport) BOOL InvokeMultiAppCard(HWND popup, const Context *before,
    const RECT *outer, const RECT *body, const wchar_t *caption, CanInvoke guard) {
    if (!caption || !*caption || !SameContext(popup, before)) return FALSE;
    Card *cards = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, MAX_CARDS * sizeof(*cards));
    if (!cards) return FALSE;
    Node nodes[MAX_NODES];
    int count = 0, indices[MAX_CARDS];
    Context context;
    int mapped = Snapshot(popup, cards, MAX_CARDS, &context, nodes, &count, indices, 1);
    BOOL success = FALSE;
    IUIAutomationInvokePattern *pattern = FindInvokePattern(nodes, cards, mapped, indices, outer, body, caption);
    if (pattern && SameContext(popup, before) && (!guard || guard()))
        success = SUCCEEDED(IUIAutomationInvokePattern_Invoke(pattern));
    CleanNodes(nodes, count);
    FreeMultiAppCards(cards);
    return success;
}
