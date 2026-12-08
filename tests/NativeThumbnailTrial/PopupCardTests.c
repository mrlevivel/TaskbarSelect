#include "../../src/NativeThumbnailTrial/MultiAppPopupCache.c"
#include <stdio.h>
#include <stdlib.h>

static void Require(int passed, const char *message) {
    if (!passed) {
        fprintf(stderr, "%s\n", message);
        exit(1);
    }
}

typedef struct {
    IUIAutomationInvokePattern base;
    ULONG references;
    int calls;
} TestPattern;

typedef struct {
    IUIAutomationElement base;
    HRESULT propertyStatus;
    VARIANT availability;
    TestPattern *pattern;
} TestElement;

static ULONG STDMETHODCALLTYPE ReleasePattern(IUIAutomationInvokePattern *self) {
    return --((TestPattern *)self)->references;
}

static HRESULT STDMETHODCALLTYPE InvokePattern(IUIAutomationInvokePattern *self) {
    ((TestPattern *)self)->calls++;
    return S_OK;
}

static HRESULT STDMETHODCALLTYPE ReadProperty(IUIAutomationElement *self, PROPERTYID id, BOOL ignoreDefault,
    VARIANT *value) {
    TestElement *element = (TestElement *)self;
    Require(id == UIA_IsInvokePatternAvailablePropertyId && ignoreDefault, "Expected cached availability property");
    *value = element->availability;
    return element->propertyStatus;
}

static HRESULT STDMETHODCALLTYPE ReadPattern(IUIAutomationElement *self, PATTERNID id, REFIID iid, void **out) {
    TestPattern *pattern = ((TestElement *)self)->pattern;
    Require(id == UIA_InvokePatternId && IsEqualIID(iid, &IID_IUIAutomationInvokePattern), "Expected cached Invoke");
    *out = pattern;
    if (!pattern) return E_NOINTERFACE;
    pattern->references++;
    return S_OK;
}

static IUIAutomationElementVtbl elementMethods = {
    .GetCachedPropertyValueEx = ReadProperty, .GetCachedPatternAs = ReadPattern
};
static IUIAutomationInvokePatternVtbl patternMethods = { .Release = ReleasePattern, .Invoke = InvokePattern };

static void TestCapability(void) {
    TestPattern pattern = { .base = {&patternMethods} };
    TestElement element = { .base = {&elementMethods}, .propertyStatus = S_OK };
    const VARTYPE types[] = { VT_BOOL, VT_BOOL, VT_EMPTY, VT_I4, VT_EMPTY };
    const VARIANT_BOOL values[] = { VARIANT_TRUE, VARIANT_FALSE, 0, 0, 0 };
    for (int i = 0; i < 5; i++) {
        element.availability.vt = types[i];
        element.availability.boolVal = values[i];
        element.propertyStatus = i == 4 ? E_FAIL : S_OK;
        element.pattern = NULL;
        Require(!CachedInvokePattern(&element.base), "No pattern must always leave right-click to Windows");
        element.pattern = &pattern;
        IUIAutomationInvokePattern *cached = CachedInvokePattern(&element.base);
        Require(cached == (i == 1 ? NULL : &pattern.base), "Honor false and otherwise require a verified pattern");
        if (cached) IUIAutomationInvokePattern_Release(cached);
        Require(pattern.references == 0 && pattern.calls == 0, "Capability lookup must release cleanly and never click");
    }
}

static void TestGroups(void) {
    Context context = { .popup = { 0, 0, 800, 300 }, .dpi = 96 };
    const wchar_t *titles[] = { L"Home", L"Pictures", L"Downloads" };
    Node nodes[6] = {0};
    Card cards[3] = {0};
    TestPattern patterns[3] = {0};
    int indices[3];
    for (int i = 0; i < 3; i++) {
        int left = 200*i;
        patterns[i].base.lpVtbl = &patternMethods;
        nodes[2*i] = (Node){ .bounds = {left,0,left+190,220}, .parentCard = -1, .card = 1, .enabled = 1,
            .invoke = &patterns[i].base, .name = (BSTR)titles[i] };
        nodes[2*i+1] = (Node){ .bounds = {left+4,45,left+185,214}, .parentCard = 2*i, .body = 1 };
    }
    Require(MapCards(nodes, 6, &context, cards, 3, indices) == 3, "Three distinct cards must map");
    for (int i = 0; i < 3; i++)
        Require(cards[i].canInvoke && Equal(cards[i].caption, titles[i]), "Distinct cards retain their captions");

    nodes[0].name = L"Downloads";
    int count = MapCards(nodes, 6, &context, cards, 3, indices);
    Require(count == 3, "Ambiguous cards must keep their places alongside their unique neighbor");
    for (int i = 0; i < 3; i += 2) {
        Require(EqualRect(&nodes[2*i].bounds, &cards[i].outer) && Contains(cards[i].outer, cards[i].body),
            "An ambiguous card must retain its hit-test geometry");
        Require(!cards[i].canInvoke && !cards[i].caption[0] &&
            !FindInvokePattern(nodes, cards, count, indices, &cards[i].outer, &cards[i].body, L"Downloads"),
            "Neither identical caption may be selected on a fresh invocation snapshot");
    }
    Card selected = cards[1];
    IUIAutomationInvokePattern *pattern = FindInvokePattern(nodes, cards, count, indices, &selected.outer,
        &selected.body, L"Pictures");
    Require(pattern == &patterns[1].base && SUCCEEDED(IUIAutomationInvokePattern_Invoke(pattern)),
        "Only the middle unique card should be activated");
    Require(patterns[0].calls == 0 && patterns[1].calls == 1 && patterns[2].calls == 0, "Wrong card invoked");
    Require(!FindInvokePattern(nodes, cards, count, indices, &cards[0].outer, &selected.body, L"Pictures"),
        "A matching caption at different bounds must be rejected");
    nodes[2].invoke = NULL;
    count = MapCards(nodes, 6, &context, cards, 3, indices);
    Require(count == 3 && Equal(cards[1].caption, L"Pictures") && !cards[1].canInvoke &&
        !FindInvokePattern(nodes, cards, count, indices, &selected.outer, &selected.body, L"Pictures"),
        "A lost pattern preserves the uniquely identifiable hover but cannot dispatch a right-click");
    nodes[2].name = L"Downloads";
    count = MapCards(nodes, 6, &context, cards, 3, indices);
    Require(count == 3 && !cards[0].caption[0] && !cards[1].caption[0] && !cards[2].caption[0],
        "All three same-titled cards must remain unresolved");
    nodes[2].bounds = nodes[0].bounds;
    Require(!MapCards(nodes, 6, &context, cards, 3, indices), "Overlapping card geometry must still be rejected");
}

int main(void) {
    TestCapability();
    TestGroups();
    puts("Native popup card capability and grouped mapping checks passed.");
    return 0;
}
