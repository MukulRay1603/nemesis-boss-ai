using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Broadcast-style HUD that also shows, in plain words, what the RL boss is thinking.
///   top card           NEMESIS vs HUNTER health bars facing off, clock, fight number and score
///   decision heat map  the boss's last 24 choices: one column per decision, one row per move,
///                      each cell shaded by the probability the policy gave that move (softmax read
///                      from the ONNX graph), the chosen move outlined, phase changes marked
///   boss brain card    what the boss is doing and what that means for you, its next move and how
///                      sure it is, all four moves as bars, its stamina against the special's cost,
///                      the moves it used in each phase, and how it reads its opponent
///   boss strip         one line under the top card (phones and very small windows): state, what
///                      to do, next move and how sure
///   centre             short titles on phase changes and when a fight ends
///   bottom-left card   controls, in keyboard play
///
/// Layout. One UI unit is one CSS pixel (UiKit.UnitsHigh), so text keeps its size on every screen.
/// Instead of shrinking cards until they are unreadable, the layout picks the richest tier that fits
/// the space left under the top card, every frame (the window, fullscreen or phone rotation can
/// change it): heat map + full brain card, heat map + compact brain card, compact brain card, or the
/// one-line strip. Cards may shrink to 85 % before a smaller tier is chosen. Nothing overlaps: the
/// right stack, the bottom-left controls card and the FPS line each have their own slot, and other
/// UI reads UiKit.HudTop to sit below the top cards. Hidden while the start screen is open.
/// Not created in -nemesisEval runs. Tab toggles it.
/// </summary>
public class BossDebugOverlay : MonoBehaviour
{
    static readonly string[] ActionNames = { "WAIT", "ATTACK", "DODGE", "SPECIAL" };
    static readonly string[] ActionShort = { "Wait", "Attack", "Dodge", "Special" };
    static readonly string[] PhaseRoman = { "I", "II", "III" };
    static readonly string[] PhaseWord = { "Composed", "Wounded", "Enraged" };
    const int Columns = 24;

    BossAgent boss;
    PlayerController player;
    GameObject root;
    CanvasGroup hudGroup;

    // versus card
    const float TopW = 940f, TopH = 108f, BarW = 330f, BarH = 14f, Lx = 28f, Rx = TopW - 28f - BarW;
    RectTransform topRoot, bossFill, bossChip, playerFill, playerChip;
    Image bossFillImg;
    TextMeshProUGUI bossPhase, bossHP, playerSub, playerHP, clock, fightNo, score;
    float bossShown = 1f, bossChipShown = 1f, bossHold, playerShown = 1f, playerChipShown = 1f, playerHold;

    // right-hand stack: heat map card above the brain card
    const float CardW = 430f, Px = 24f, Inner = 382f;
    const float HeatH = 150f, BrainH = 452f, CompactH = 282f, Gap = 12f;
    static readonly float[] TierH = { HeatH + Gap + BrainH, HeatH + Gap + CompactH, CompactH };
    const float MinScale = 0.85f;
    RectTransform stack, brainEdge;
    GameObject heatCard, lower;
    int tier = -2;

    // brain card
    Image stateDot, stateProgress;
    TextMeshProUGUI stateLabel, stateHint, moveName, movePct, staminaText;
    RectTransform stateProgressRt;
    readonly UiKit.Bar[] rowBars = new UiKit.Bar[4];
    readonly TextMeshProUGUI[] rowName = new TextMeshProUGUI[4], rowPct = new TextMeshProUGUI[4];
    UiKit.Bar stamina;
    Color stateCol = Color.white;
    readonly RectTransform[,] mixSeg = new RectTransform[3, 4];
    readonly float[,] mixShown = new float[3, 4];
    const float MixW = 86f;   // fits a third of the card minus the label (116 - 26), with room to spare
    readonly int[,] phaseMix = new int[3, 4];
    GameObject profileRow;
    readonly UiKit.Bar[] profileBars = new UiKit.Bar[4];

    // heat map
    struct Decision { public float[] p; public int a; public int phase; }
    readonly List<Decision> history = new List<Decision>();
    readonly Image[,] cells = new Image[Columns, 4];
    readonly Outline[,] cellOutline = new Outline[Columns, 4];
    readonly Image[] phaseTicks = new Image[Columns];

    // one-line strip (phones, very small windows)
    const float StripW = 620f, StripH = 46f;
    RectTransform stripRoot;
    Image stripDot;
    TextMeshProUGUI stripLeft, stripRight;

    // controls card (keyboard play)
    const float ControlsW = 452f, ControlsH = 46f;
    CanvasGroup controls;
    RectTransform controlsRoot;
    bool controlsFit;

    // centre title
    TextMeshProUGUI titleBig, titleSmall;
    CanvasGroup titleGroup;
    RectTransform titleRoot;
    float titleT = 99f;

    int seenDecisions = -1, lastPhase;
    int fights = 1, bossWins, playerWins, timeouts;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        foreach (var f in new[] { "-nemesisEval", "-nemesisTrain", "-noOverlay" })
            if (System.Array.IndexOf(args, f) >= 0) return;
        var b = FindObjectOfType<BossAgent>();
        if (b == null) return;
        BossAgent.CaptureProbs = true;   // runs before BossAgent.Start(), where the model is loaded
        new GameObject("BossDebugOverlay").AddComponent<BossDebugOverlay>().boss = b;
    }

    public bool Visible => root != null && root.activeSelf;
    public void SetVisible(bool v) { if (root != null) root.SetActive(v); }

    void Start()
    {
        player = boss.player != null ? boss.player.GetComponent<PlayerController>() : null;
        EpisodeStats.Ended += OnEnded;
        GameFlow.ModeChanged += ResetScore;   // fights behind the home screen do not count
        HideWorldLabels();
        Build();
    }

    void OnDestroy() { EpisodeStats.Ended -= OnEnded; GameFlow.ModeChanged -= ResetScore; }

    void ResetScore()
    {
        fights = 1; bossWins = playerWins = timeouts = 0;
        history.Clear();
        System.Array.Clear(phaseMix, 0, phaseMix.Length);
        titleT = 99f;
    }

    void HideWorldLabels()
    {
        foreach (var t in new[] { boss.transform, boss.player })
            if (t != null)
                foreach (Transform c in t)
                    if (c.name.StartsWith("Label_")) c.gameObject.SetActive(false);
        foreach (var l in FindObjectsOfType<CombatLabel>()) l.enabled = false;
    }

    bool Human => player != null && player.humanControlled;

    void OnEnded(EpisodeResult r)
    {
        string you = Human ? "You" : "The hunter";
        if (r.outcome == "BOSS_WIN") { bossWins++; ShowTitle("NEMESIS PREVAILS", Human ? "You fall" : "The hunter falls"); }
        else if (r.outcome == "PLAYER_WIN") { playerWins++; ShowTitle("NEMESIS FALLS", $"{you} prevail" + (Human ? "" : "s")); }
        else { timeouts++; ShowTitle("TIME", "No victor"); }
        fights++;
    }

    void ShowTitle(string big, string small)
    {
        if (titleBig == null) return;
        titleBig.text = big;
        titleSmall.text = small;
        titleT = 0f;
    }

    // ── Build ────────────────────────────────────────────────────────────
    void Build()
    {
        var canvas = UiKit.MakeCanvas(transform, "HudCanvas", 50);
        root = canvas.gameObject;
        var rt = (RectTransform)root.transform;
        var hud = new GameObject("Hud", typeof(RectTransform));
        hud.transform.SetParent(rt, false);
        var hrt = (RectTransform)hud.transform;
        hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one; hrt.offsetMin = hrt.offsetMax = Vector2.zero;
        hudGroup = hud.AddComponent<CanvasGroup>();
        hudGroup.alpha = 0f;

        BuildVersus(hrt);
        BuildStack(hrt);
        BuildStrip(hrt);

        // Controls card, bottom left (keyboard play only)
        var ctl = UiKit.Card(hrt, "Controls", new Vector2(0f, 0f), new Vector2(28, 28), new Vector2(ControlsW, ControlsH));
        UiKit.Label(ctl, "WASD  move      SPACE  attack      SHIFT  dash", 15, new Vector2(0, -12),
                    new Vector2(ControlsW, 22), TextAlignmentOptions.Center, 2f, UiKit.Muted);
        controlsRoot = (RectTransform)ctl.parent;
        controls = controlsRoot.gameObject.AddComponent<CanvasGroup>();
        controls.alpha = 0f;

        // Centre title
        titleRoot = UiKit.Group(hrt, "Title", new Vector2(0.5f, 0.5f), new Vector2(0, 140), new Vector2(900, 96));
        titleGroup = titleRoot.gameObject.AddComponent<CanvasGroup>();
        titleGroup.alpha = 0f;
        titleBig = UiKit.Label(titleRoot, "", 48, Vector2.zero, new Vector2(900, 58), TextAlignmentOptions.Center, 20f);
        titleSmall = UiKit.Label(titleRoot, "", 18, new Vector2(0, -64), new Vector2(900, 26), TextAlignmentOptions.Center, 6f, UiKit.Muted);
    }

    void BuildVersus(RectTransform rt)
    {
        var top = UiKit.Card(rt, "Versus", new Vector2(0.5f, 1f), new Vector2(0, -28), new Vector2(TopW, TopH));
        topRoot = (RectTransform)top.parent;
        UiKit.Label(top, "NEMESIS", 24, new Vector2(Lx, -14), new Vector2(BarW, 30), TextAlignmentOptions.Left, 9f);
        UiKit.Label(top, "AI BOSS", 13, new Vector2(Lx, -22), new Vector2(BarW, 20), TextAlignmentOptions.Right, 4f, UiKit.Faint);
        UiKit.Pill(top, new Vector2(Lx, -54), new Vector2(BarW, BarH), UiKit.Track, "Track");
        bossChip = UiKit.Pill(top, new Vector2(Lx, -54), new Vector2(BarW, BarH), new Color(1f, 0.9f, 0.75f, 0.5f), "Chip").rectTransform;
        bossFillImg = UiKit.Pill(top, new Vector2(Lx, -54), new Vector2(BarW, BarH), UiKit.Phase[0], "Fill");
        bossFill = bossFillImg.rectTransform;
        foreach (float f in new[] { 0.33f, 0.66f })
            UiKit.Pill(top, new Vector2(Lx + BarW * f - 1f, -50), new Vector2(2f, 22f), new Color(1, 1, 1, 0.55f), "Tick");
        bossPhase = UiKit.Label(top, "", 14, new Vector2(Lx, -78), new Vector2(BarW, 20), TextAlignmentOptions.Left, 3f);
        bossHP = UiKit.Label(top, "", 14, new Vector2(Lx, -78), new Vector2(BarW, 20), TextAlignmentOptions.Right, 1f, UiKit.Muted);

        UiKit.Label(top, "HUNTER", 24, new Vector2(Rx, -14), new Vector2(BarW, 30), TextAlignmentOptions.Right, 9f);
        playerSub = UiKit.Label(top, "", 13, new Vector2(Rx, -22), new Vector2(BarW, 20), TextAlignmentOptions.Left, 4f, UiKit.Faint);
        UiKit.Pill(top, new Vector2(Rx, -54), new Vector2(BarW, BarH), UiKit.Track, "Track");
        playerChip = UiKit.Pill(top, new Vector2(Rx, -54), new Vector2(BarW, BarH), new Color(1f, 0.65f, 0.6f, 0.55f), "Chip").rectTransform;
        playerFill = UiKit.Pill(top, new Vector2(Rx, -54), new Vector2(BarW, BarH), new Color(0.55f, 0.85f, 1f), "Fill").rectTransform;
        playerHP = UiKit.Label(top, "", 14, new Vector2(Rx, -78), new Vector2(BarW, 20), TextAlignmentOptions.Left, 1f, UiKit.Muted);

        // Centre column: exactly the gap between the two bars.
        float cx = Lx + BarW, cw = Rx - cx;
        fightNo = UiKit.Label(top, "", 13, new Vector2(cx, -12), new Vector2(cw, 18), TextAlignmentOptions.Center, 5f, UiKit.Muted);
        clock = UiKit.Label(top, "", 38, new Vector2(cx, -30), new Vector2(cw, 44), TextAlignmentOptions.Center, 2f);
        score = UiKit.Label(top, "", 13, new Vector2(cx, -78), new Vector2(cw, 20), TextAlignmentOptions.Center, 2f, UiKit.Muted);
    }

    void BuildStack(RectTransform rt)
    {
        stack = UiKit.Group(rt, "BossStack", new Vector2(1f, 0f), new Vector2(-28, 28), new Vector2(CardW, TierH[0]));

        // ── Decision heat map
        var heat = UiKit.Card(stack, "HeatMap", new Vector2(0f, 1f), Vector2.zero, new Vector2(CardW, HeatH));
        heatCard = heat.parent.gameObject;
        UiKit.Label(heat, "DECISION HEAT MAP", 13, new Vector2(Px, -16), new Vector2(Inner, 18), TextAlignmentOptions.Left, 5f, UiKit.Muted);
        UiKit.Label(heat, "last 24 choices, newest right", 13, new Vector2(Px, -16), new Vector2(Inner, 18), TextAlignmentOptions.Right, 0f, UiKit.Faint);
        const float labelW = 64f, gx = Px + labelW, gw = Inner - labelW, cellGap = 2f, rowH = 18f, rowGap = 4f, gy = -48f;
        float cw = (gw - cellGap * (Columns - 1)) / Columns;
        for (int a = 0; a < 4; a++)
        {
            float y = gy - a * (rowH + rowGap);
            UiKit.Label(heat, ActionShort[a], 13, new Vector2(Px, y), new Vector2(labelW, rowH), TextAlignmentOptions.MidlineLeft, 0f, UiKit.Muted);
            for (int c = 0; c < Columns; c++)
            {
                var cell = UiKit.Pill(heat, new Vector2(gx + c * (cw + cellGap), y), new Vector2(cw, rowH), new Color(1, 1, 1, 0.08f), "Cell");
                cell.sprite = null;   // square cells read better as a grid
                var o = cell.gameObject.AddComponent<Outline>();
                o.effectColor = new Color(1f, 1f, 1f, 0.95f);
                o.effectDistance = new Vector2(1.5f, -1.5f);
                o.enabled = false;
                cells[c, a] = cell;
                cellOutline[c, a] = o;
            }
        }
        for (int c = 0; c < Columns; c++)
        {
            phaseTicks[c] = UiKit.Pill(heat, new Vector2(gx + c * (cw + cellGap) - cellGap * 0.5f - 1f, gy + 4f),
                                       new Vector2(2f, 4 * (rowH + rowGap) + 2f), Color.white, "PhaseTick");
            phaseTicks[c].gameObject.SetActive(false);
        }

        // ── Boss brain card (top part is the compact card; "lower" adds the rest)
        var card = UiKit.Card(stack, "BossBrain", new Vector2(0f, 0f), Vector2.zero, new Vector2(CardW, BrainH));
        brainEdge = (RectTransform)card.parent;
        UiKit.Label(card, "BOSS BRAIN", 13, new Vector2(Px, -18), new Vector2(Inner, 18), TextAlignmentOptions.Left, 7f, UiKit.Muted);
        UiKit.Label(card, "a neural network, live", 13, new Vector2(Px, -18), new Vector2(Inner, 18), TextAlignmentOptions.Right, 0f, UiKit.Faint);

        // What it is doing, and what that means for the player
        stateDot = UiKit.Pill(card, new Vector2(Px, -55), new Vector2(12, 12), Color.white, "Dot");
        stateLabel = UiKit.Label(card, "", 20, new Vector2(Px + 20, -46), new Vector2(240, 28), TextAlignmentOptions.MidlineLeft, 4f);
        stateHint = UiKit.Label(card, "", 15, new Vector2(Px, -46), new Vector2(Inner, 28), TextAlignmentOptions.MidlineRight, 1f);
        UiKit.Pill(card, new Vector2(Px, -80), new Vector2(Inner, 4f), UiKit.Track, "StateTrack");
        stateProgress = UiKit.Pill(card, new Vector2(Px, -80), new Vector2(Inner, 4f), Color.white, "StateFill");
        stateProgressRt = stateProgress.rectTransform;

        // Next move and how sure it is
        UiKit.Label(card, "NEXT MOVE", 13, new Vector2(Px, -98), new Vector2(Inner, 18), TextAlignmentOptions.Left, 5f, UiKit.Faint);
        UiKit.Label(card, "HOW SURE", 13, new Vector2(Px, -98), new Vector2(Inner, 18), TextAlignmentOptions.Right, 5f, UiKit.Faint);
        moveName = UiKit.Label(card, "", 34, new Vector2(Px, -116), new Vector2(Inner, 40), TextAlignmentOptions.MidlineLeft, 3f);
        movePct = UiKit.Label(card, "", 34, new Vector2(Px, -116), new Vector2(Inner, 40), TextAlignmentOptions.MidlineRight, 1f);

        // All four moves: name | bar | percent, each row on one baseline
        const float nameW = 80f, pctW = 92f, barX = Px + nameW, barW = Inner - nameW - pctW - 12f;
        for (int a = 0; a < 4; a++)
        {
            float y = -166f - a * 26f;
            rowName[a] = UiKit.Label(card, ActionShort[a], 15, new Vector2(Px, y), new Vector2(nameW, 22), TextAlignmentOptions.MidlineLeft, 1f, UiKit.Muted);
            rowBars[a] = new UiKit.Bar(card, new Vector2(barX, y - 7f), barW, 8f, UiKit.Action[a]);
            rowPct[a] = UiKit.Label(card, "", 15, new Vector2(Px + Inner - pctW, y), new Vector2(pctW, 22), TextAlignmentOptions.MidlineRight, 0f, UiKit.Muted);
        }

        var low = UiKit.Group(card, "Lower", new Vector2(0f, 1f), Vector2.zero, new Vector2(CardW, BrainH));
        lower = low.gameObject;
        UiKit.Pill(low, new Vector2(Px, -282), new Vector2(Inner, 1f), UiKit.Track, "Divider");

        // Stamina against the special's cost
        UiKit.Label(low, "STAMINA", 13, new Vector2(Px, -296), new Vector2(Inner, 18), TextAlignmentOptions.Left, 5f, UiKit.Faint);
        staminaText = UiKit.Label(low, "", 13, new Vector2(Px, -296), new Vector2(Inner, 18), TextAlignmentOptions.Right, 0f, UiKit.Muted);
        stamina = new UiKit.Bar(low, new Vector2(Px, -320), Inner, 7f, new Color(0.55f, 0.9f, 0.7f));
        float cost = Mathf.Clamp01(BossAgent.SpecialCost / 100f);
        UiKit.Pill(low, new Vector2(Px + Inner * cost - 1f, -316), new Vector2(2f, 15f), UiKit.Action[3], "CostMark");

        // Moves used per phase: three equal columns across the card
        UiKit.Label(low, "MOVES USED, BY PHASE", 13, new Vector2(Px, -342), new Vector2(Inner, 18), TextAlignmentOptions.Left, 5f, UiKit.Faint);
        float colW = (Inner - 2 * 16f) / 3f;
        for (int ph = 0; ph < 3; ph++)
        {
            float x = Px + ph * (colW + 16f);
            UiKit.Label(low, PhaseRoman[ph], 13, new Vector2(x, -362), new Vector2(24, 18), TextAlignmentOptions.MidlineLeft, 0f, UiKit.Muted);
            var track = UiKit.Pill(low, new Vector2(x + 26f, -367), new Vector2(MixW, 8f), UiKit.Track, "MixTrack");
            track.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            for (int a = 0; a < 4; a++)
            {
                var seg = new GameObject("Seg", typeof(RectTransform), typeof(Image));
                seg.transform.SetParent(track.transform, false);
                var srt = (RectTransform)seg.transform;
                srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(0, 0.5f);
                srt.sizeDelta = new Vector2(0, 8f);
                var img = seg.GetComponent<Image>();
                img.color = UiKit.Action[a];
                img.raycastTarget = false;
                mixSeg[ph, a] = srt;
            }
        }

        // How it reads its opponent (models with the 4 profile inputs): four equal columns
        var prt = UiKit.Group(low, "Profile", new Vector2(0f, 1f), Vector2.zero, new Vector2(CardW, BrainH));
        profileRow = prt.gameObject;
        UiKit.Label(prt, "HOW IT READS ITS OPPONENT", 13, new Vector2(Px, -388), new Vector2(Inner, 18), TextAlignmentOptions.Left, 5f, UiKit.Faint);
        string[] pn = { "Aggression", "Evasion", "Range", "Pressure" };
        float pw = (Inner - 3 * 12f) / 4f;
        for (int i = 0; i < 4; i++)
        {
            float x = Px + i * (pw + 12f);
            UiKit.Label(prt, pn[i], 13, new Vector2(x, -408), new Vector2(pw, 18), TextAlignmentOptions.Left, 0f, UiKit.Muted);
            profileBars[i] = new UiKit.Bar(prt, new Vector2(x, -430), pw, 5f, new Color(1f, 0.82f, 0.5f));
        }
    }

    void BuildStrip(RectTransform rt)
    {
        var s = UiKit.Card(rt, "BossStrip", new Vector2(0.5f, 1f), new Vector2(0, -150), new Vector2(StripW, StripH));
        stripRoot = (RectTransform)s.parent;
        stripDot = UiKit.Pill(s, new Vector2(18, -17), new Vector2(12, 12), Color.white, "Dot");
        stripLeft = UiKit.Label(s, "", 16, new Vector2(38, 0), new Vector2(StripW * 0.6f - 38, StripH), TextAlignmentOptions.MidlineLeft, 2f);
        stripRight = UiKit.Label(s, "", 16, new Vector2(StripW * 0.4f, 0), new Vector2(StripW * 0.6f - 18, StripH), TextAlignmentOptions.MidlineRight, 1f);
        stripLeft.richText = stripRight.richText = true;
        stripRoot.gameObject.SetActive(false);
    }

    // ── Helpers ──────────────────────────────────────────────────────────
    static void SetBar(RectTransform rt, float x0, float frac, float width, float h, float alpha, bool fromRight)
    {
        float w = Mathf.Clamp01(frac) * width;
        float drawn = Mathf.Max(w, h);
        rt.sizeDelta = new Vector2(drawn, h);
        rt.anchoredPosition = new Vector2(fromRight ? x0 + width - drawn : x0, rt.anchoredPosition.y);
        var img = rt.GetComponent<Image>();
        var c = img.color;
        c.a = Mathf.Clamp01(w / h) * alpha;
        img.color = c;
    }

    static void Drain(ref float shown, ref float chip, ref float hold, float target, float dt)
    {
        shown = Mathf.Lerp(shown, target, 1f - Mathf.Exp(-14f * dt));
        if (target < chip - 0.001f)
        {
            hold += dt;
            if (hold > 0.45f) chip = Mathf.Lerp(chip, target, 1f - Mathf.Exp(-4f * dt));
        }
        else { chip = target; hold = 0f; }
    }

    static (string label, string hint, Color col) Describe(BossAgent.BossState s, int action) => s switch
    {
        BossAgent.BossState.Telegraph => (action == 3 ? "CHARGING SPECIAL" : "WINDING UP", "dash now", new Color(1f, 0.78f, 0.42f)),
        BossAgent.BossState.Attack => (action == 3 ? "SPECIAL STRIKE" : "STRIKING", "too late to dodge", new Color(1f, 0.48f, 0.42f)),
        BossAgent.BossState.Recovery => ("RECOVERING", "open: hit it", new Color(0.56f, 0.95f, 0.72f)),
        BossAgent.BossState.Dodge => ("SIDESTEPPING", "", UiKit.Action[2]),
        _ => ("DECIDING", "", UiKit.Muted),
    };

    static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

    // ── Per frame ────────────────────────────────────────────────────────
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Tab)) root.SetActive(!root.activeSelf);
        if (boss == null || !boss.enabled || !root.activeSelf) return;
        float dt = Time.unscaledDeltaTime;

        bool covered = GameFlow.StartScreenOpen || SettingsMenu.IsOpen || Study.SurveyOpen;   // full-screen panels
        hudGroup.alpha = Mathf.Lerp(hudGroup.alpha, covered ? 0f : 1f, 1f - Mathf.Exp(-8f * dt));   // unscaled: the survey pauses time

        int phase = Mathf.Clamp(boss.currentPhase, 0, 2);
        if (boss.Decisions != seenDecisions)
        {
            if (seenDecisions >= 0)
            {
                int a = Mathf.Clamp(boss.LastAction, 0, 3);
                phaseMix[phase, a]++;
                history.Add(new Decision { p = (float[])boss.LastProbs.Clone(), a = a, phase = phase });
                if (history.Count > Columns) history.RemoveAt(0);
            }
            seenDecisions = boss.Decisions;
        }
        if (phase > lastPhase) ShowTitle("PHASE " + PhaseRoman[phase], PhaseWord[phase]);
        lastPhase = phase;

        // Hidden behind a menu (the home screen runs for as long as nobody plays): keep the history
        // above, skip the layout and text work.
        if (covered && hudGroup.alpha < 0.01f) return;
        Layout();
        UpdateVersus(phase, dt);
        UpdateBrain(dt);
        UpdateHeat();

        bool showControls = Human && !TouchControls.Active && controlsFit;
        controls.alpha = Mathf.Lerp(controls.alpha, showControls ? 1f : 0f, 1f - Mathf.Exp(-6f * dt));

        titleT += Time.deltaTime;
        float alpha = titleT < 0.35f ? titleT / 0.35f : titleT < 1.9f ? 1f : Mathf.Clamp01(1f - (titleT - 1.9f) / 0.6f);
        titleGroup.alpha = alpha;
        titleRoot.localScale = Vector3.one * Mathf.Min(1f, (UiKit.UnitsWide - 32f) / 900f) * (1f + 0.04f * (1f - Mathf.Clamp01(titleT / 0.5f)));
    }

    /// Places every card for the current screen (in units, one per CSS pixel) and picks the tier.
    void Layout()
    {
        float W = UiKit.UnitsWide, H = UiKit.UnitsHigh, m = UiKit.Margin;
        bool touch = TouchControls.Active;

        // Top card: centred, full size whenever the width allows it. On touch screens it also keeps
        // clear of the round MENU button in the top-right corner (84 units, 28 from the edges).
        float sideClear = touch ? 2f * (28f + 84f + 12f) : 2f * m;
        float ts = Mathf.Min(1f, (W - sideClear) / TopW);
        topRoot.localScale = Vector3.one * ts;
        topRoot.anchoredPosition = new Vector2(0f, -m);
        float versusBottom = m + TopH * ts;

        // Right stack: the richest tier that fits under the top card at >= 85 % scale.
        // Touch screens keep the right side for the Attack and Dash buttons: strip only.
        float avail = H - versusBottom - 12f - m;
        float sideMax = (W - 2f * m) * 0.5f;
        int pick = -1;
        float s = 1f;
        if (!touch)
            for (int i = 0; i < TierH.Length; i++)
            {
                s = Mathf.Min(1f, avail / TierH[i], sideMax / CardW);
                if (s >= MinScale) { pick = i; break; }
            }
        if (pick != tier)
        {
            tier = pick;
            stack.gameObject.SetActive(tier >= 0);
            if (tier >= 0)
            {
                heatCard.SetActive(tier <= 1);
                lower.SetActive(tier == 0);
                float bh = tier == 0 ? BrainH : CompactH;
                brainEdge.sizeDelta = new Vector2(CardW, bh);
                ((RectTransform)brainEdge.GetChild(1)).sizeDelta = new Vector2(CardW, bh);   // content rect
                stack.sizeDelta = new Vector2(CardW, TierH[tier]);
            }
            stripRoot.gameObject.SetActive(tier < 0);
        }
        float stackW = 0f;
        if (tier >= 0)
        {
            stack.localScale = Vector3.one * s;
            stack.anchoredPosition = new Vector2(-m, m);
            stackW = CardW * s;
        }

        // Strip under the top card when no card fits.
        float hudTop = versusBottom;
        if (tier < 0)
        {
            float ss = Mathf.Min(1f, (W - 2f * m) / StripW);
            stripRoot.localScale = Vector3.one * ss;
            stripRoot.anchoredPosition = new Vector2(0f, -(versusBottom + 8f));
            hudTop = versusBottom + 8f + StripH * ss;
        }
        UiKit.HudTop = hudTop;

        // Controls card: bottom left, above the FPS line, never under the stack.
        float room = W - 2f * m - (stackW > 0f ? stackW + 16f : 0f);
        float cs = Mathf.Min(1f, room / ControlsW);
        controlsFit = cs >= 0.7f;
        controlsRoot.localScale = Vector3.one * Mathf.Max(cs, 0.01f);
        controlsRoot.anchoredPosition = new Vector2(m, m + (SettingsMenu.FpsVisible ? 26f : 0f));

        // Title: centred, but never up into the top cards.
        float ty = Mathf.Min(140f, H * 0.5f - hudTop - 58f);
        titleRoot.anchoredPosition = new Vector2(0f, ty);
    }

    void UpdateVersus(int phase, float dt)
    {
        float bhp = Mathf.Max(0, boss.bossHP);
        Drain(ref bossShown, ref bossChipShown, ref bossHold, bhp / boss.maxHP, dt);
        var pc = UiKit.Phase[phase];
        bossFillImg.color = new Color(pc.r, pc.g, pc.b, bossFillImg.color.a);
        SetBar(bossFill, Lx, bossShown, BarW, BarH, 1f, false);
        SetBar(bossChip, Lx, bossChipShown, BarW, BarH, 0.5f, false);
        bossPhase.text = $"PHASE {PhaseRoman[phase]}  ·  {PhaseWord[phase].ToUpperInvariant()}";
        bossPhase.color = Color.Lerp(bossPhase.color, pc, 1f - Mathf.Exp(-6f * dt));
        bossHP.text = $"{bhp:0} / {boss.maxHP:0}";
        if (player != null)
        {
            float php = Mathf.Max(0, player.playerHP);
            Drain(ref playerShown, ref playerChipShown, ref playerHold, php / player.maxHP, dt);
            SetBar(playerFill, Rx, playerShown, BarW, BarH, 1f, true);
            SetBar(playerChip, Rx, playerChipShown, BarW, BarH, 0.55f, true);
            playerHP.text = $"{php:0} / {player.maxHP:0}";
            playerSub.text = Human ? "YOU" : HunterBrain.Active ? "AI HUNTER" : "SCRIPTED BOT";
        }
        int secs = Mathf.FloorToInt(boss.EpisodeTime);
        clock.text = $"{secs / 60}:{secs % 60:00}";
        fightNo.text = $"FIGHT {fights:00}";
        score.text = $"BOSS {bossWins}  ·  {playerWins} {(Human ? "YOU" : "HUNTER")}";
    }

    void UpdateBrain(float dt)
    {
        var s = boss.currentBossState;
        int chosen = Mathf.Clamp(boss.LastAction, 0, 3);
        var (label, hint, col) = Describe(s, chosen);
        if (!Human) hint = "";
        stateCol = Color.Lerp(stateCol, col, 1f - Mathf.Exp(-12f * dt));
        float p = boss.LastProbs[chosen];

        if (tier < 0)
        {
            stripDot.color = stateCol;
            stripLeft.text = hint.Length > 0 ? $"{label}   <color=#{Hex(col)}>{hint}</color>" : label;
            stripRight.text = $"<alpha=#88><size=13>NEXT</size><alpha=#FF>  <color=#{Hex(UiKit.Action[chosen])}>{ActionNames[chosen]}</color>  {p * 100f:0}%";
            return;
        }

        stateDot.color = stateCol;
        stateLabel.text = label;
        stateHint.text = hint;
        stateHint.color = col;
        float dur = s switch
        {
            BossAgent.BossState.Telegraph => boss.telegraphDuration,
            BossAgent.BossState.Attack => boss.attackDuration,
            BossAgent.BossState.Recovery => boss.recoveryDuration,
            BossAgent.BossState.Dodge => boss.dodgeDuration,
            _ => boss.idleDuration,
        };
        float left = Mathf.Clamp01(boss.StateTimeLeft / Mathf.Max(0.01f, dur));
        SetBar(stateProgressRt, Px, left, Inner, 4f, 0.9f, false);
        stateProgress.color = new Color(stateCol.r, stateCol.g, stateCol.b, stateProgress.color.a);

        moveName.text = ActionNames[chosen];
        moveName.color = Color.Lerp(moveName.color, UiKit.Action[chosen], 1f - Mathf.Exp(-12f * dt));
        movePct.text = $"{p * 100f:0}%";
        for (int a = 0; a < 4; a++)
        {
            bool masked = boss.LastMask[a] < 0.5f;
            rowBars[a].Set(masked ? 0f : boss.LastProbs[a], 12f);
            rowPct[a].text = masked ? "no stamina" : $"{boss.LastProbs[a] * 100f:0}%";
            var c = a == chosen ? UiKit.Text : UiKit.Muted;
            rowName[a].color = c;
            rowPct[a].color = masked ? UiKit.Faint : c;
        }
        if (!lower.activeSelf) return;

        float st = boss.Stamina;
        stamina.Set(st / 100f, 8f);
        staminaText.text = st >= BossAgent.SpecialCost || BossAgent.LegacySpecial
            ? $"{st:0} / 100   special ready"
            : $"{st:0} / 100   special needs {BossAgent.SpecialCost:0}";

        for (int ph = 0; ph < 3; ph++)
        {
            int n = 0;
            for (int a = 0; a < 4; a++) n += phaseMix[ph, a];
            float x = 0f;
            for (int a = 0; a < 4; a++)
            {
                float f = n == 0 ? 0f : (float)phaseMix[ph, a] / n;
                mixShown[ph, a] = Mathf.Lerp(mixShown[ph, a], f, 1f - Mathf.Exp(-6f * dt));
                float w = mixShown[ph, a] * MixW;
                mixSeg[ph, a].anchoredPosition = new Vector2(x, 0);
                mixSeg[ph, a].sizeDelta = new Vector2(w, 8f);
                x += w;
            }
        }

        bool showProfile = boss.UsesProfile;
        if (profileRow.activeSelf != showProfile) profileRow.SetActive(showProfile);
        if (showProfile)
        {
            var pr = boss.Profile;
            profileBars[0].Set(pr.Aggression, 6f);
            profileBars[1].Set(pr.Evasion, 6f);
            profileBars[2].Set(pr.Range, 6f);
            profileBars[3].Set(pr.Pressure, 6f);
        }
    }

    void UpdateHeat()
    {
        if (!heatCard.activeInHierarchy) return;
        int n = history.Count;
        for (int c = 0; c < Columns; c++)
        {
            int i = n - Columns + c;                      // newest column on the right
            bool has = i >= 0;
            for (int a = 0; a < 4; a++)
            {
                var cell = cells[c, a];
                if (!has) { cell.color = new Color(1, 1, 1, 0.05f); cellOutline[c, a].enabled = false; continue; }
                var d = history[i];
                float p = Mathf.Clamp01(d.p[a]);
                var col = UiKit.Action[a];
                cell.color = new Color(col.r, col.g, col.b, 0.10f + 0.90f * Mathf.Sqrt(p));
                cellOutline[c, a].enabled = d.a == a;
            }
            bool phaseChange = has && i > 0 && history[i].phase != history[i - 1].phase;
            phaseTicks[c].gameObject.SetActive(phaseChange);
            if (phaseChange) phaseTicks[c].color = UiKit.Phase[history[i].phase];
        }
    }
}
