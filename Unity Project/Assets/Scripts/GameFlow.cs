using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Home screen and game mode.
///   Watch  the co-trained RL hunter fights the AI boss (the scripted bot with -watchBot)
///   Fight  you control the hunter (WASD, Space / click to attack, Shift to dash)
///
/// The home screen sits over a real fight: the AI boss against the AI hunter, slowed to 0.3x by
/// TimeDirector and filmed by ArenaCamera's slow orbit. Its parts:
///   left column    kicker, title, one-line pitch, FIGHT / WATCH / SETTINGS, key hint
///   live readout   the background boss's decision as it happens (its network's softmax)
///   consent card   opt-in for anonymous study data: nothing chosen until the player chooses, two
///                  equal buttons, what is collected in plain words, how to withdraw (Settings)
///   letterbox      thin bars that slide in with the slow motion (also while paused)
/// Mouse, keyboard (W/S or arrows, Enter, 1-3) and touch all work. The layout follows UiKit's
/// units (one per CSS pixel): wide screens put the consent card bottom right and show the live
/// readout top right; narrow ones put the consent card under the column and drop the readout;
/// short ones drop the pitch line before shrinking anything.
/// Choosing a mode starts a fresh fight at 1x. Settings > Main menu returns here.
/// Not created in -nemesisEval, -nemesisTrain or -nemesisRecord runs.
/// </summary>
public class GameFlow : MonoBehaviour
{
    public static bool HumanMode { get; private set; }
    public static event System.Action ModeChanged;
    public static bool StartScreenOpen { get; private set; }
    public static int ClosedFrame { get; private set; } = -1;

    static GameFlow instance;
    BossAgent boss;
    PlayerController player;
    CanvasGroup screen;
    bool open = true;
    float openT;

    static readonly string[] ActionNames = { "WAIT", "ATTACK", "DODGE", "SPECIAL" };
    static readonly string[] ActionShort = { "Wait", "Attack", "Dodge", "Special" };

    // layout
    RectTransform canvasRt, column, consentRoot, liveRoot, barTop, barBottom;
    const float ColW = 480f, ColH = 452f, TagH = 70f;
    const float ConsentW = 540f, ConsentH = 178f, ConsentSmallH = 52f, LiveW = 340f, LiveH = 196f;
    const float LetterboxFrac = 0.055f;

    // column
    TextMeshProUGUI kicker, title, titleR, titleB, tagline, keyHint;
    Image focusBar;
    float hitPulse, barY;
    bool barInit;
    class Item { public RectTransform rt; public TextMeshProUGUI name, sub; public float x; public System.Action act; }
    readonly List<Item> items = new List<Item>();
    int focus;
    const float ItemsTop = 214f, ItemH = 66f;

    // consent
    GameObject consentFull, consentSmall;
    TextMeshProUGUI consentSmallText;
    Image noBg, yesBg;
    int consentFocus = -1;   // 0 = no, 1 = yes, while the keyboard focus is on the consent buttons

    // live readout
    Image liveDot;
    TextMeshProUGUI liveState, liveFoot;
    readonly UiKit.Bar[] liveBars = new UiKit.Bar[4];
    readonly TextMeshProUGUI[] liveName = new TextMeshProUGUI[4], livePct = new TextMeshProUGUI[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        bool preview = System.Array.IndexOf(args, "-startScreen") >= 0;   // show it in a recording, for stills
        foreach (var f in new[] { "-nemesisEval", "-nemesisTrain", "-nemesisRecord" })
            if (System.Array.IndexOf(args, f) >= 0 && !(preview && f == "-nemesisRecord")) return;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        var b = FindObjectOfType<BossAgent>();
        if (b == null || b.player == null) return;
        instance = new GameObject("GameFlow").AddComponent<GameFlow>();
        instance.boss = b;
        instance.player = b.player.GetComponent<PlayerController>();
    }

    public static void SetMode(bool human)
    {
        if (instance == null) return;
        HumanMode = human;
        instance.player.humanControlled = human;
        instance.boss.ResetEpisode();   // fresh fight in the new mode
        ModeChanged?.Invoke();
    }

    /// Leave the home screen into Fight (human) or Watch, as the menu items do. Used by PerfProbe.
    public static void StartFromHome(bool human) { if (instance != null && instance.open) instance.Choose(human); }

    /// Back to the home screen (Settings > Main menu): the AI fight resumes behind it.
    public static void OpenHome()
    {
        if (instance == null || instance.open) return;
        instance.open = true;
        instance.openT = 0f;
        instance.focus = 0;
        instance.consentFocus = -1;
        StartScreenOpen = true;
        PlayerController.InputBlocked = true;
        SetMode(false);
    }

    void Start()
    {
        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        var canvas = UiKit.MakeCanvas(transform, "HomeCanvas", 90);
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        canvasRt = (RectTransform)canvas.transform;

        barTop = LetterboxBar("LetterboxTop", 1f);
        barBottom = LetterboxBar("LetterboxBottom", 0f);

        var root = new GameObject("Home", typeof(RectTransform));
        root.transform.SetParent(canvasRt, false);
        var rrt = (RectTransform)root.transform;
        rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one; rrt.offsetMin = rrt.offsetMax = Vector2.zero;
        screen = root.AddComponent<CanvasGroup>();

        // Shading so text reads over a moving scene: dark from the left edge, and from the bottom.
        Shade(rrt, "LeftShade", true);
        Shade(rrt, "BottomShade", false);

        BuildColumn(rrt);
        BuildConsent(rrt);
        BuildLive(rrt);

        CombatEvents.Hit += OnHit;
        StartScreenOpen = true;
        PlayerController.InputBlocked = true;
        SetMode(false);   // the fight behind the menu is AI against AI
    }

    void OnDestroy() => CombatEvents.Hit -= OnHit;
    void OnHit(Vector3 p, float d, bool byBoss, bool special) { if (open) hitPulse = Mathf.Max(hitPulse, special ? 1f : 0.6f); }

    // ── Building blocks ──────────────────────────────────────────────────
    RectTransform LetterboxBar(string name, float y)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(canvasRt, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0, y); rt.anchorMax = new Vector2(1, y); rt.pivot = new Vector2(0.5f, y);
        rt.sizeDelta = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.color = new Color(0.01f, 0.01f, 0.02f, 1f);
        img.raycastTarget = false;
        return rt;
    }

    static void Shade(RectTransform parent, string name, bool horizontal)
    {
        var tex = new Texture2D(horizontal ? 256 : 1, horizontal ? 1 : 256, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < 256; i++)
        {
            float t = i / 255f;   // 0 at the left (or bottom) edge
            float a = horizontal ? Mathf.Pow(Mathf.Clamp01(1f - t / 0.62f), 1.6f) * 0.9f
                                 : Mathf.Pow(Mathf.Clamp01(1f - t / 0.45f), 1.8f) * 0.7f;
            var c = new Color(0.02f, 0.025f, 0.04f, a);
            if (horizontal) tex.SetPixel(i, 0, c); else tex.SetPixel(0, i, c);
        }
        tex.Apply();
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
    }

    /// Invisible hit area that focuses on hover and acts on click or tap.
    class HitZone : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        public System.Action onEnter, onClick;
        public void OnPointerEnter(PointerEventData e) => onEnter?.Invoke();
        public void OnPointerClick(PointerEventData e) => onClick?.Invoke();
    }

    static HitZone HitArea(RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject("Hit", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        go.GetComponent<Image>().color = new Color(0, 0, 0, 0);
        return go.AddComponent<HitZone>();
    }

    void BuildColumn(RectTransform rt)
    {
        column = UiKit.Group(rt, "Column", new Vector2(0f, 1f), new Vector2(80, -80), new Vector2(ColW, ColH));

        kicker = UiKit.Label(column, "A BOSS DRIVEN BY A NEURAL NETWORK", 13, new Vector2(2, 0), new Vector2(ColW, 18),
                             TextAlignmentOptions.Left, 7f, UiKit.Phase[0]);
        titleR = UiKit.Label(column, "NEMESIS", 84, new Vector2(0, -22), new Vector2(ColW + 60, 100), TextAlignmentOptions.Left, 22f,
                             new Color(1f, 0.25f, 0.35f, 0f));
        titleB = UiKit.Label(column, "NEMESIS", 84, new Vector2(0, -22), new Vector2(ColW + 60, 100), TextAlignmentOptions.Left, 22f,
                             new Color(0.25f, 0.85f, 1f, 0f));
        title = UiKit.Label(column, "NEMESIS", 84, new Vector2(0, -22), new Vector2(ColW + 60, 100), TextAlignmentOptions.Left, 22f);
        tagline = UiKit.Label(column, "It learned to fight by fighting. Every move it makes is chosen live by a policy trained with reinforcement learning.",
                              17, new Vector2(2, -128), new Vector2(ColW - 40, 52), TextAlignmentOptions.TopLeft, 0f, UiKit.Muted);
        tagline.enableWordWrapping = true;

        focusBar = UiKit.Pill(column, new Vector2(0, -ItemsTop), new Vector2(3f, 52f), UiKit.Phase[0], "FocusBar");
        AddItem("FIGHT", "you against the boss", () => Choose(true));
        AddItem("WATCH", "the boss against an AI hunter", () => Choose(false));
        AddItem("SETTINGS", "graphics, camera, sound, privacy", () => SettingsMenu.Open());

        keyHint = UiKit.Label(column, "", 13, new Vector2(2, -(ItemsTop + 3 * ItemH + 16)), new Vector2(ColW, 18),
                              TextAlignmentOptions.Left, 4f, UiKit.Faint);
    }

    void AddItem(string name, string sub, System.Action act)
    {
        int index = items.Count;
        var g = UiKit.Group(column, name, new Vector2(0f, 1f), new Vector2(0, -(ItemsTop + index * ItemH)), new Vector2(ColW, ItemH));
        var it = new Item { rt = g, act = act };
        it.name = UiKit.Label(g, name, 30, new Vector2(20, -2), new Vector2(ColW - 20, 36), TextAlignmentOptions.Left, 10f);
        it.sub = UiKit.Label(g, sub, 14, new Vector2(21, -38), new Vector2(ColW - 20, 20), TextAlignmentOptions.Left, 1f, UiKit.Muted);
        var h = HitArea(g, Vector2.zero, new Vector2(ColW - 60, ItemH - 6));
        h.onEnter = () => { focus = index; consentFocus = -1; };
        h.onClick = () => { focus = index; if (open && !SettingsMenu.IsOpen) act(); };
        items.Add(it);
    }

    void BuildConsent(RectTransform rt)
    {
        var c = UiKit.Card(rt, "Consent", new Vector2(1f, 0f), new Vector2(-28, 28), new Vector2(ConsentW, ConsentH),
                           new Color(0.05f, 0.06f, 0.09f, 0.86f));
        consentRoot = (RectTransform)c.parent;
        const float px = 22f, inner = ConsentW - 2 * px;

        var full = UiKit.Group(c, "Full", new Vector2(0f, 1f), Vector2.zero, new Vector2(ConsentW, ConsentH));
        consentFull = full.gameObject;
        UiKit.Label(full, "HELP TUNE THE BOSS", 13, new Vector2(px, -16), new Vector2(inner, 18), TextAlignmentOptions.Left, 6f);
        UiKit.Label(full, "optional", 13, new Vector2(px, -16), new Vector2(inner, 18), TextAlignmentOptions.Right, 1f, UiKit.Faint);
        var body = UiKit.Label(full,
            "Share anonymous fight data (moves, hits, fight length) and two quick ratings, to compare two boss versions. " +
            "No name, account or IP address. The game is the same either way. Change it anytime in Settings; " +
            "switching it off also deletes what was sent.",
            14, new Vector2(px, -40), new Vector2(inner, 80), TextAlignmentOptions.TopLeft, 0f, UiKit.Muted);   // up to 4 lines
        body.enableWordWrapping = true;
        float bw = (inner - 12f) * 0.5f;
        noBg = ConsentButton(full, "NO THANKS", new Vector2(px, -128), bw, false);
        yesBg = ConsentButton(full, "YES, SHARE", new Vector2(px + bw + 12f, -128), bw, true);

        var small = UiKit.Group(c, "Small", new Vector2(0f, 1f), Vector2.zero, new Vector2(ConsentW, ConsentSmallH));
        consentSmall = small.gameObject;
        consentSmallText = UiKit.Label(small, "", 14, new Vector2(px, 0), new Vector2(inner, ConsentSmallH),
                                       TextAlignmentOptions.MidlineLeft, 1f, UiKit.Muted);
        consentSmallText.richText = true;
        HitArea(small, Vector2.zero, new Vector2(ConsentW, ConsentSmallH)).onClick = () => { if (!SettingsMenu.IsOpen) SettingsMenu.Open(); };
    }

    Image ConsentButton(RectTransform parent, string label, Vector2 pos, float w, bool yes)
    {
        // Both choices look the same (same size, weight and colour): no nudge either way.
        var bg = UiKit.Pill(parent, pos, new Vector2(w, 34f), new Color(1f, 1f, 1f, 0.08f), label);
        UiKit.Label(parent, label, 14, pos, new Vector2(w, 34f), TextAlignmentOptions.Center, 5f);
        var h = HitArea(parent, pos, new Vector2(w, 34f));
        h.onEnter = () => consentFocus = yes ? 1 : 0;
        h.onClick = () => { if (!SettingsMenu.IsOpen) { Study.SetConsent(yes); consentFocus = -1; } };
        return bg;
    }

    void BuildLive(RectTransform rt)
    {
        var c = UiKit.Card(rt, "Live", new Vector2(1f, 1f), new Vector2(-28, -28), new Vector2(LiveW, LiveH),
                           new Color(0.05f, 0.06f, 0.09f, 0.7f));
        liveRoot = (RectTransform)c.parent;
        const float px = 20f, inner = LiveW - 2 * px;
        liveDot = UiKit.Pill(c, new Vector2(px, -20), new Vector2(8, 8), new Color(1f, 0.3f, 0.3f), "Dot");
        UiKit.Label(c, "LIVE  ·  THE FIGHT BEHIND THIS MENU", 12, new Vector2(px + 16, -15), new Vector2(inner - 16, 18),
                    TextAlignmentOptions.Left, 4f, UiKit.Muted);
        liveState = UiKit.Label(c, "", 15, new Vector2(px, -40), new Vector2(inner, 22), TextAlignmentOptions.Left, 2f);
        liveState.richText = true;
        for (int a = 0; a < 4; a++)
        {
            float y = -72f - a * 24f;
            liveName[a] = UiKit.Label(c, ActionShort[a], 14, new Vector2(px, y), new Vector2(70, 20), TextAlignmentOptions.MidlineLeft, 0f, UiKit.Muted);
            liveBars[a] = new UiKit.Bar(c, new Vector2(px + 74, y - 7f), inner - 74 - 52, 6f, UiKit.Action[a]);
            livePct[a] = UiKit.Label(c, "", 14, new Vector2(px + inner - 48, y), new Vector2(48, 20), TextAlignmentOptions.MidlineRight, 0f, UiKit.Muted);
        }
        liveFoot = UiKit.Label(c, "", 12, new Vector2(px, -172), new Vector2(inner, 18), TextAlignmentOptions.Left, 2f, UiKit.Faint);
    }

    // ── Flow ─────────────────────────────────────────────────────────────
    void Choose(bool human)
    {
        if (!open) return;
        open = false;
        StartScreenOpen = false;
        ClosedFrame = Time.frameCount;
        PlayerController.InputBlocked = false;
        SetMode(human);
        AudioFX.Click();
    }

    void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        openT += dt;
        float lb = UiKit.UnitsHigh * LetterboxFrac * TimeDirector.Cinematic;
        barTop.sizeDelta = new Vector2(0, lb);
        barBottom.sizeDelta = new Vector2(0, lb);

        bool shown = open && !SettingsMenu.IsOpen;   // Settings opened from home hides the home UI behind it
        screen.alpha = Mathf.Lerp(screen.alpha, shown ? 1f : 0f, 1f - Mathf.Exp(-(shown ? 6f : 12f) * dt));
        screen.blocksRaycasts = open && !SettingsMenu.IsOpen;
        screen.gameObject.SetActive(open || screen.alpha > 0.01f);
        if (!screen.gameObject.activeSelf) return;

        if (!Study.Available || Study.Decision != "") consentFocus = -1;
        if (open && !SettingsMenu.IsOpen && !Study.SurveyOpen && Time.frameCount != SettingsMenu.ClosedFrame) Keys();
        Layout();
        Animate(dt);
        UpdateConsent();
        UpdateLive();
    }

    void Keys()
    {
        int n = items.Count;
        bool undecided = Study.Available && Study.Decision == "";
        int slots = n + (undecided ? 2 : 0);              // the consent buttons join the cycle until answered
        int cur = consentFocus >= 0 ? n + consentFocus : focus;
        if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) cur = (cur + 1) % slots;
        else if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) cur = (cur + slots - 1) % slots;
        else if (consentFocus >= 0 && (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))) cur = n;
        else if (consentFocus >= 0 && (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))) cur = n + 1;
        if (cur >= n) consentFocus = cur - n; else { consentFocus = -1; focus = cur; }

        for (int i = 0; i < n; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) { focus = i; consentFocus = -1; items[i].act(); return; }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (consentFocus >= 0) { Study.SetConsent(consentFocus == 1); consentFocus = -1; }
            else items[focus].act();
        }
    }

    void Layout()
    {
        float W = UiKit.UnitsWide, H = UiKit.UnitsHigh, m = UiKit.Margin;
        float bar = H * LetterboxFrac;            // the bars' final height (layout ignores the ramp, so nothing jumps)
        bool available = Study.Available;         // no endpoint: no consent card at all
        bool undecided = available && Study.Decision == "";
        bool wide = W >= 1040f;
        float cH = !available ? 0f : undecided ? ConsentH : ConsentSmallH;
        float left = Mathf.Max(m, W * 0.07f);
        consentRoot.gameObject.SetActive(available);

        // Consent card: bottom right beside the column when there is room (most screens, phones in
        // landscape included), otherwise under the column.
        float side = W - (left + ColW) - 2f * m;
        bool beside = side >= ConsentW * 0.7f;
        float cs = Mathf.Min(1f, (beside ? side : W - 2f * m) / ConsentW);
        consentRoot.localScale = Vector3.one * cs;
        consentRoot.sizeDelta = new Vector2(ConsentW, cH);
        ((RectTransform)consentRoot.GetChild(1)).sizeDelta = new Vector2(ConsentW, cH);   // content rect
        if (beside)
        {
            consentRoot.anchorMin = consentRoot.anchorMax = consentRoot.pivot = new Vector2(1f, 0f);
            consentRoot.anchoredPosition = new Vector2(-m, bar + m);
        }
        else
        {
            consentRoot.anchorMin = consentRoot.anchorMax = consentRoot.pivot = new Vector2(0f, 0f);
            consentRoot.anchoredPosition = new Vector2(Mathf.Min(left, W - m - ConsentW * cs), bar + m);
        }

        // Live readout: top right, only where there is room beside the column.
        bool showLive = wide && H >= 560f && W - (left + ColW) > LiveW + 2f * m;
        liveRoot.gameObject.SetActive(showLive);
        if (showLive) liveRoot.anchoredPosition = new Vector2(-m, -(bar + m));

        // Column: centred vertically in its space; on short screens the pitch line goes first,
        // then the column shrinks.
        float top = bar + m, bottom = bar + m + (beside || !available ? 0f : cH * cs + 16f);
        float room = H - top - bottom;
        bool dropTag = room < ColH * 0.85f;
        tagline.gameObject.SetActive(!dropTag);
        float lift = dropTag ? TagH : 0f;
        float colH = ColH - lift;
        float s = Mathf.Min(1f, room / colH, (W - left - m) / ColW);
        column.localScale = Vector3.one * s;
        for (int i = 0; i < items.Count; i++)
            items[i].rt.anchoredPosition = new Vector2(0f, -(ItemsTop - lift + i * ItemH));
        keyHint.rectTransform.anchoredPosition = new Vector2(2, -(ItemsTop - lift + items.Count * ItemH + 16));
        column.anchoredPosition = new Vector2(left, -(top + Mathf.Max(0f, room - colH * s) * 0.5f));

        keyHint.text = TouchControls.Active ? "TAP TO CHOOSE" : "W / S  choose      ENTER  select      1  2  3  shortcuts";
    }

    void Animate(float dt)
    {
        // Intro: title settles, then the items slide in one after another.
        float intro = 1f - Mathf.Pow(1f - Mathf.Clamp01(openT / 0.6f), 3f);
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            float k = Mathf.Clamp01((openT - 0.15f - i * 0.07f) / 0.45f);
            k = 1f - (1f - k) * (1f - k) * (1f - k);
            bool f = i == focus && consentFocus < 0;
            it.x = Mathf.Lerp(it.x, f ? 14f : 0f, 1f - Mathf.Exp(-16f * dt));
            float slide = (1f - k) * -40f;
            it.name.rectTransform.anchoredPosition = new Vector2(20 + it.x + slide, -2);
            it.sub.rectTransform.anchoredPosition = new Vector2(21 + it.x + slide, -38);
            it.name.alpha = k * (f ? 1f : 0.6f);
            it.sub.alpha = k * (f ? 0.85f : 0.45f);
        }
        title.alpha = intro;
        title.characterSpacing = Mathf.Lerp(40f, 22f, intro);
        tagline.alpha = intro * 0.9f;
        keyHint.alpha = Mathf.Clamp01((openT - 0.6f) / 0.4f);

        // Accent colour follows the phase of the fight behind the menu.
        var pc = UiKit.Phase[Mathf.Clamp(boss.currentPhase, 0, 2)];
        kicker.color = new Color(pc.r, pc.g, pc.b, intro);
        focusBar.color = new Color(pc.r, pc.g, pc.b, consentFocus < 0 ? intro : 0f);
        float ty = items[focus].rt.anchoredPosition.y - 4f;
        barY = barInit ? Mathf.Lerp(barY, ty, 1f - Mathf.Exp(-18f * dt)) : ty;
        barInit = true;
        focusBar.rectTransform.anchoredPosition = new Vector2(0, barY);

        // A blow landing in the background splits the title's colour for a moment.
        hitPulse = Mathf.Max(0f, hitPulse - dt * 3.5f);
        float off = 5f * hitPulse;
        titleR.rectTransform.anchoredPosition = new Vector2(-off, -22);
        titleB.rectTransform.anchoredPosition = new Vector2(off, -22);
        titleR.alpha = titleB.alpha = 0.55f * hitPulse * intro;
        titleR.characterSpacing = titleB.characterSpacing = title.characterSpacing;
    }

    void UpdateConsent()
    {
        if (!Study.Available) return;
        string d = Study.Decision;
        bool undecided = d == "";
        consentFull.SetActive(undecided);
        consentSmall.SetActive(!undecided);
        if (undecided)
        {
            noBg.color = new Color(1f, 1f, 1f, consentFocus == 0 ? 0.24f : 0.08f);
            yesBg.color = new Color(1f, 1f, 1f, consentFocus == 1 ? 0.24f : 0.08f);
        }
        else
            consentSmallText.text = d == "join"
                ? "Sharing anonymous fight data: <color=#8FE3B0>on</color>.   Change it in Settings."
                : "Sharing anonymous fight data: off.   Change it in Settings.";
    }

    void UpdateLive()
    {
        if (!liveRoot.gameObject.activeSelf) return;
        int chosen = Mathf.Clamp(boss.LastAction, 0, 3);
        string state = boss.currentBossState switch
        {
            BossAgent.BossState.Telegraph => "winding up",
            BossAgent.BossState.Attack => "striking",
            BossAgent.BossState.Recovery => "recovering",
            BossAgent.BossState.Dodge => "sidestepping",
            _ => "deciding",
        };
        // Text only when it changes: no strings built every frame.
        int stateKey = chosen * 8 + (int)boss.currentBossState;
        if (stateKey != lastStateKey)
        {
            lastStateKey = stateKey;
            liveState.text = $"<color=#{ColorUtility.ToHtmlStringRGB(UiKit.Action[chosen])}>{ActionNames[chosen]}</color>   <size=13><alpha=#99>{state}</size>";
        }
        for (int a = 0; a < 4; a++)
        {
            float p = boss.LastProbs[a];
            liveBars[a].Set(p, 10f);
            int pct = Mathf.RoundToInt(p * 100f);
            if (pct != lastPct[a]) { lastPct[a] = pct; livePct[a].SetText("{0}%", pct); }
            var c = a == chosen ? UiKit.Text : UiKit.Muted;
            liveName[a].color = c; livePct[a].color = c;
        }
        liveDot.color = new Color(1f, 0.3f, 0.3f, 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 3.2f));
        int bhp = Mathf.CeilToInt(Mathf.Max(0, boss.bossHP)), php = Mathf.CeilToInt(Mathf.Max(0, player.playerHP));
        if (bhp != lastBhp || php != lastPhp)
        {
            lastBhp = bhp; lastPhp = php;
            liveFoot.SetText("BOSS {0} HP   ·   HUNTER {1} HP   ·   0.3x SPEED", bhp, php);
        }
    }
    int lastStateKey = -1, lastBhp = -1, lastPhp = -1;
    readonly int[] lastPct = { -1, -1, -1, -1 };
}
