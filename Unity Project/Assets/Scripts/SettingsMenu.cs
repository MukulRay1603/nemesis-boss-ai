using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// In-game settings (Esc), in the same minimal style as the HUD: a soft scrim instead of a panel,
/// segmented choices with a sliding underline, and pill switches.
///   Graphics  Auto / Low / Medium / High / Ultra
///   Camera    Third person / Broadcast
///   Display   AI overlay, FPS counter
/// Also shows a small FPS readout and a key hint that fades out after a few seconds.
/// Not created in -nemesisEval or -nemesisRecord runs.
/// </summary>
public class SettingsMenu : MonoBehaviour
{
    class Segmented
    {
        public readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>();
        public RectTransform underline;
        public int selected;
        public float x, w;
    }

    class Switch
    {
        public Image track;
        public RectTransform knob;
        public bool on;
        public float t;
    }

    CanvasGroup menu;
    bool open;
    TextMeshProUGUI fpsText, hint, autoNote;
    RectTransform content;

    /// True while the FPS line is on screen (the HUD leaves room for it).
    public static bool FpsVisible { get; private set; }
    /// True while the settings menu is open (the HUD fades out behind it).
    public static bool IsOpen { get; private set; }
    /// Frame the menu closed on, so the same key press does not also act on the screen below.
    public static int ClosedFrame { get; private set; } = -1;
    static SettingsMenu instance;
    TextMeshProUGUI header, footHint;
    GameObject modeRow, mainMenuBtn, privacyRow;
    RectTransform modeGroupRt;
    Segmented[] segs; Switch[] switches;   // built once: no arrays per frame
    RectTransform resumeBtn;
    TextMeshProUGUI resumeLabel;
    Switch shareSwitch;

    /// Opens the menu (the home screen's SETTINGS item).
    public static void Open() { if (instance != null && !instance.open) { instance.SetOpen(true); AudioFX.Click(); } }
    public static void Close() { if (instance != null && instance.open) instance.SetOpen(false); }
    CanvasGroup hintGroup;
    float hintT;
    Segmented quality, camera, mode;
    Switch overlaySwitch, fpsSwitch, musicSwitch, sfxSwitch;
    bool showFps = true;
    float fpsAccum; int fpsFrames;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        bool preview = System.Array.IndexOf(args, "-menuPreview") >= 0;   // open the menu, e.g. to record a still of it
        if (System.Array.IndexOf(args, "-nemesisEval") >= 0) return;
        if (System.Array.IndexOf(args, "-nemesisRecord") >= 0 && !preview) return;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        instance = new GameObject("SettingsMenu").AddComponent<SettingsMenu>();
    }

    void Start()
    {
        showFps = !TouchControls.Active;   // keep the phone screen clean; still available in the menu
        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        var canvas = UiKit.MakeCanvas(transform, "SettingsCanvas", 100);
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        var rt = (RectTransform)canvas.transform;

        // FPS line: bottom left (the HUD keeps that slot free for it). Key hint: just under the HUD's top cards.
        fpsText = UiKit.Label(rt, "", 13, new Vector2(28, 28), new Vector2(420, 18), TextAlignmentOptions.Left, 3f,
                              UiKit.Faint, new Vector2(0f, 0f));
        fpsText.rectTransform.pivot = new Vector2(0f, 0f);
        hint = UiKit.Label(rt, "ESC  settings      TAB  overlay      C  camera      M  music", 14, new Vector2(0, -150),
                           new Vector2(720, 20), TextAlignmentOptions.Center, 3f, UiKit.Muted, new Vector2(0.5f, 1f));
        hint.rectTransform.pivot = new Vector2(0.5f, 1f);
        hintGroup = hint.gameObject.AddComponent<CanvasGroup>();

        // Menu: soft scrim + centred content
        var m = new GameObject("Menu", typeof(RectTransform), typeof(Image));
        m.transform.SetParent(rt, false);
        var mrt = (RectTransform)m.transform;
        mrt.anchorMin = Vector2.zero;
        mrt.anchorMax = Vector2.one;
        mrt.offsetMin = mrt.offsetMax = Vector2.zero;
        m.GetComponent<Image>().color = new Color(0.03f, 0.035f, 0.06f, 0.74f);   // the slowed fight stays visible behind, text stays readable
        menu = m.AddComponent<CanvasGroup>();

        const float W = 640f;
        var c = UiKit.Group(mrt, "Content", new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(W, 680));
        content = c;
        header = UiKit.Label(c, "SETTINGS", 26, Vector2.zero, new Vector2(W, 36), TextAlignmentOptions.Center, 20f);
        UiKit.Pill(c, new Vector2(W * 0.5f - 18, -50), new Vector2(36, 2), UiKit.Faint, "Rule");

        Section(c, "GRAPHICS", -88);
        quality = MakeSegmented(c, new[] { "Auto", "Low", "Medium", "High", "Ultra" }, -112, W, i =>
        {
            if (i == 0) QualityPresets.ApplyAuto();
            else QualityPresets.Apply((QualityPresets.Preset)(i - 1), false);
        });
        autoNote = UiKit.Label(c, "", 13, new Vector2(40, -152), new Vector2(W - 80, 40), TextAlignmentOptions.Top, 1f, UiKit.Faint);
        autoNote.enableWordWrapping = true;   // the GPU name can be long: wrap to two lines inside the panel
        autoNote.overflowMode = TextOverflowModes.Ellipsis;

        Section(c, "CAMERA", -206);
        camera = MakeSegmented(c, new[] { "Third person", "Broadcast" }, -230, W, i =>
            ArenaCamera.SetMode(i == 0 ? ArenaCamera.Mode.ThirdPerson : ArenaCamera.Mode.Broadcast));

        Section(c, "DISPLAY AND SOUND", -290);
        float colA = W * 0.5f - 250, colB = W * 0.5f + 40;
        overlaySwitch = MakeSwitch(c, "AI overlay", new Vector2(colA, -316), () =>
        {
            var o = FindObjectOfType<BossDebugOverlay>();
            if (o != null) o.SetVisible(!o.Visible);
        });
        fpsSwitch = MakeSwitch(c, "FPS counter", new Vector2(colB, -316), () => showFps = !showFps);
        musicSwitch = MakeSwitch(c, "Music", new Vector2(colA, -352), () => AudioFX.SetMusic(!AudioFX.MusicOn));
        sfxSwitch = MakeSwitch(c, "Sound effects", new Vector2(colB, -352), () => AudioFX.SetSfx(!AudioFX.SfxOn));

        // Privacy: only when the study is on (an endpoint is set); otherwise the rows below move up.
        var privacyGroup = UiKit.Group(c, "PrivacyRow", new Vector2(0f, 1f), Vector2.zero, new Vector2(W, 680));
        privacyRow = privacyGroup.gameObject;
        Section(privacyGroup, "PRIVACY", -404);
        shareSwitch = MakeSwitch(privacyGroup, "Share anonymous fight data", new Vector2(colA, -430), () =>
            Study.SetConsent(Study.Decision != "join"), 320f);
        UiKit.Label(privacyGroup, "Moves, hits, fight length and two ratings. No name, account or IP address. Off deletes what was sent.",
                    13, new Vector2(40, -462), new Vector2(W - 80, 18), TextAlignmentOptions.Center, 0f, UiKit.Faint);

        var modeGroup = UiKit.Group(c, "ModeRow", new Vector2(0f, 1f), Vector2.zero, new Vector2(W, 680));
        modeRow = modeGroup.gameObject;
        modeGroupRt = modeGroup;
        Section(modeGroup, "MODE", -506);
        mode = MakeSegmented(modeGroup, new[] { "Fight", "Watch" }, -530, W, i => GameFlow.SetMode(i == 0));

        resumeBtn = PillButton(c, "RESUME", new Vector2(W * 0.5f - 190, -600), 180, () => SetOpen(false), out resumeLabel);
        mainMenuBtn = PillButton(c, "MAIN MENU", new Vector2(W * 0.5f + 10, -600), 180, () => { SetOpen(false); GameFlow.OpenHome(); }, out _).gameObject;
        footHint = UiKit.Label(c, "", 13, new Vector2(0, -656), new Vector2(W, 18), TextAlignmentOptions.Center, 6f, UiKit.Faint);
        segs = new[] { quality, camera, mode };
        switches = new[] { overlaySwitch, fpsSwitch, musicSwitch, sfxSwitch, shareSwitch };

        SetOpen(System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-menuPreview") >= 0, true);
        QualityPresets.Changed += Sync;
        GameFlow.ModeChanged += Sync;
        TouchControls.MenuPressed += ToggleFromTouch;
        ArenaCamera.ModeChanged += Sync;
        AudioFX.Changed += Sync;
        Sync();
    }

    void OnDestroy()
    {
        QualityPresets.Changed -= Sync;
        GameFlow.ModeChanged -= Sync;
        TouchControls.MenuPressed -= ToggleFromTouch;
        ArenaCamera.ModeChanged -= Sync;
        AudioFX.Changed -= Sync;
    }

    RectTransform PillButton(RectTransform parent, string label, Vector2 pos, float w, System.Action onClick, out TextMeshProUGUI text)
    {
        var bg = UiKit.Pill(parent, pos, new Vector2(w, 40f), new Color(1f, 1f, 1f, 0.1f), label);
        bg.raycastTarget = true;
        text = UiKit.Label(parent, label, 15, pos, new Vector2(w, 40f), TextAlignmentOptions.Center, 6f);
        var b = bg.gameObject.AddComponent<Button>();
        var cb = b.colors;
        cb.normalColor = Color.white; cb.highlightedColor = new Color(2.2f, 2.2f, 2.2f, 1f); cb.pressedColor = new Color(1.4f, 1.4f, 1.4f, 1f);
        cb.fadeDuration = 0.1f;
        b.colors = cb;
        b.onClick.AddListener(() => { onClick(); AudioFX.Click(); });
        text.transform.SetParent(bg.transform, true);
        return bg.rectTransform;
    }

    void Section(RectTransform parent, string title, float y) =>
        UiKit.Label(parent, title, 13, new Vector2(0, y), new Vector2(640, 18), TextAlignmentOptions.Center, 10f, UiKit.Faint);

    Segmented MakeSegmented(RectTransform parent, string[] items, float y, float width, System.Action<int> onPick)
    {
        var seg = new Segmented();
        const float gap = 34f;
        var widths = new float[items.Length];
        float total = 0f;
        for (int i = 0; i < items.Length; i++)
        {
            var probe = UiKit.Label(parent, items[i], 18, Vector2.zero, new Vector2(300, 26));
            widths[i] = probe.GetPreferredValues(items[i]).x;
            Destroy(probe.gameObject);
            total += widths[i] + (i > 0 ? gap : 0);
        }
        float x = (width - total) * 0.5f;
        for (int i = 0; i < items.Length; i++)
        {
            int idx = i;
            var l = UiKit.Label(parent, items[i], 18, new Vector2(x, y), new Vector2(widths[i], 26), TextAlignmentOptions.Center, 1f);
            l.raycastTarget = true;
            var b = l.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => { onPick(idx); Sync(); });
            seg.labels.Add(l);
            x += widths[i] + gap;
        }
        seg.underline = UiKit.Pill(parent, new Vector2(0, y - 30), new Vector2(10, 2), UiKit.Text, "Underline").rectTransform;
        seg.x = -1f;
        return seg;
    }

    Switch MakeSwitch(RectTransform parent, string label, Vector2 pos, System.Action onToggle, float labelW = 180f)
    {
        var s = new Switch();
        s.track = UiKit.Pill(parent, pos + new Vector2(0, -4), new Vector2(36, 18), UiKit.Track, "SwitchTrack");
        s.track.raycastTarget = true;
        s.knob = UiKit.Pill(parent, pos + new Vector2(2, -6), new Vector2(14, 14), UiKit.Text, "Knob").rectTransform;
        var l = UiKit.Label(parent, label, 16, pos + new Vector2(50, 0), new Vector2(labelW, 24), TextAlignmentOptions.Left, 1f);
        l.raycastTarget = true;
        foreach (var go in new[] { s.track.gameObject, l.gameObject })
        {
            var b = go.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => { onToggle(); AudioFX.Click(); Sync(); });
        }
        return s;
    }

    void Sync()
    {
        if (quality == null) return;
        quality.selected = QualityPresets.IsAuto ? 0 : (int)QualityPresets.Current + 1;
        camera.selected = ArenaCamera.CurrentMode == ArenaCamera.Mode.ThirdPerson ? 0 : 1;
        mode.selected = GameFlow.HumanMode ? 0 : 1;
        var rec = QualityPresets.Detect(out string why);
        autoNote.text = QualityPresets.IsAuto && QualityPresets.AutoNote.Length > 0
            ? $"Running {QualityPresets.Current}. {QualityPresets.AutoNote}"
            : $"Running {QualityPresets.Current}.   Auto starts at {rec} for {why}, then adjusts to the frame rate it measures.";
        var o = FindObjectOfType<BossDebugOverlay>();
        overlaySwitch.on = o != null && o.Visible;
        fpsSwitch.on = showFps;
        musicSwitch.on = AudioFX.MusicOn;
        sfxSwitch.on = AudioFX.SfxOn;
        shareSwitch.on = Study.Decision == "join";
    }

    void ToggleFromTouch() { SetOpen(!open); hintT = 0f; }

    void SetOpen(bool v, bool instant = false)
    {
        if (open && !v) ClosedFrame = Time.frameCount;
        open = v;
        IsOpen = v;
        menu.blocksRaycasts = v;
        menu.interactable = v;
        if (instant) menu.alpha = v ? 1f : 0f;
        if (v) Sync();
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        // Ignore the Esc that just closed the start screen (same frame).
        // Esc closes the menu from anywhere; it opens it (pauses) only during a fight.
        if (Input.GetKeyDown(KeyCode.Escape) && !Study.SurveyOpen && Time.frameCount != GameFlow.ClosedFrame)
        {
            if (open) { SetOpen(false); hintT = 0f; }
            else if (!GameFlow.StartScreenOpen) { SetOpen(true); hintT = 0f; }
        }
        // Q while paused: back to the main menu (the button needs a pointer).
        if (open && !GameFlow.StartScreenOpen && Input.GetKeyDown(KeyCode.Q) && !Study.SurveyOpen)
        { SetOpen(false); GameFlow.OpenHome(); }
        bool home = GameFlow.StartScreenOpen;
        header.text = home ? "SETTINGS" : "PAUSED";
        modeRow.SetActive(!home);
        mainMenuBtn.SetActive(!home);
        resumeLabel.text = home ? "BACK" : "RESUME";
        bool privacy = Study.Available;
        privacyRow.SetActive(privacy);
        float up = privacy ? 0f : 98f;                         // close the gap the privacy rows leave
        modeGroupRt.anchoredPosition = new Vector2(modeGroupRt.anchoredPosition.x, up);
        resumeBtn.anchoredPosition = new Vector2(home ? 640f * 0.5f - 90 : 640f * 0.5f - 190, -600 + up);
        mainMenuBtn.GetComponent<RectTransform>().anchoredPosition = new Vector2(640f * 0.5f + 10, -600 + up);
        footHint.rectTransform.anchoredPosition = new Vector2(0, -656 + up);
        footHint.text = TouchControls.Active ? "" : home ? "ESC  back" : "ESC  resume      Q  main menu";
        if (!GameFlow.StartScreenOpen && !Study.SurveyOpen) PlayerController.InputBlocked = open;   // the survey owns input while open

        menu.alpha = UiKit.Ease(menu.alpha, open ? 1f : 0f, 12f);
        menu.gameObject.SetActive(menu.alpha > 0.01f || open);
        menu.transform.localScale = Vector3.one * (1f + 0.02f * (1f - menu.alpha));

        // Hint: visible for a few seconds after start or after closing the menu.
        if (GameFlow.StartScreenOpen) hintT = 0f;   // count from when the fight view appears
        hintT += dt;
        float m = UiKit.Margin;
        hint.rectTransform.anchoredPosition = new Vector2(0f, -(UiKit.HudTop + 10f));
        hint.rectTransform.localScale = Vector3.one * Mathf.Min(1f, (UiKit.UnitsWide - 2f * m) / 720f);
        fpsText.rectTransform.anchoredPosition = new Vector2(m, m);
        content.sizeDelta = new Vector2(640f, 680f - up);       // keeps the shorter panel centred
        content.localScale = Vector3.one * UiKit.Fit(660f, 700f - up);
        hintGroup.alpha = UiKit.Ease(hintGroup.alpha, !open && !GameFlow.StartScreenOpen && hintT < 6f && !TouchControls.Active ? 1f : 0f, 3f);

        bool shown = menu.gameObject.activeSelf;
        if (shown) foreach (var seg in segs)
        {
            var l = (RectTransform)seg.labels[seg.selected].transform;
            float tx = l.anchoredPosition.x, tw = l.sizeDelta.x;
            seg.x = seg.x < 0 ? tx : UiKit.Ease(seg.x, tx, 14f);
            seg.w = seg.w <= 0 ? tw : UiKit.Ease(seg.w, tw, 14f);
            seg.underline.anchoredPosition = new Vector2(seg.x, seg.underline.anchoredPosition.y);
            seg.underline.sizeDelta = new Vector2(seg.w, 2f);
            for (int i = 0; i < seg.labels.Count; i++)
                seg.labels[i].color = Color.Lerp(seg.labels[i].color, i == seg.selected ? UiKit.Text : UiKit.Faint,
                                                 1f - Mathf.Exp(-12f * dt));
        }
        if (shareSwitch != null && privacy) shareSwitch.on = Study.Decision == "join";
        if (shown) foreach (var s in switches)
        {
            s.t = UiKit.Ease(s.t, s.on ? 1f : 0f, 14f);
            var p = s.knob.anchoredPosition;
            s.knob.anchoredPosition = new Vector2(s.track.rectTransform.anchoredPosition.x + 2 + 18 * s.t, p.y);
            s.track.color = Color.Lerp(UiKit.Track, new Color(0.52f, 0.84f, 1f, 0.9f), s.t);
        }

        fpsAccum += dt;
        fpsFrames++;
        if (fpsAccum >= 0.5f)
        {
            float fps = fpsFrames / fpsAccum;
            fpsAccum = 0f;
            fpsFrames = 0;
            fpsText.text = $"{fps:0} FPS   ·   {1000f / Mathf.Max(fps, 1f):0.0} MS   ·   {QualityPresets.Current.ToString().ToUpperInvariant()}";
        }
        FpsVisible = showFps && !GameFlow.StartScreenOpen;   // the home screen stays clean
        fpsText.gameObject.SetActive(FpsVisible);
    }
}
