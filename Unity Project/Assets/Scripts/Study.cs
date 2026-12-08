using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using TMPro;
using Unity.Sentis;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Opt-in player study (docs/PLAYER_STUDY.md).
///
/// Off unless an endpoint is configured: on the web, window.NEMESIS_STUDY_URL in the page;
/// in a desktop build, -studyUrl URL. With no endpoint nothing here is created, and the game
/// is exactly the shipped 3.1 game.
///
/// Consent lives on the home screen (GameFlow) and in Settings: off until the player chooses, and
/// the choice is kept in this browser (PlayerPrefs study.decision). The choice can be made even
/// when no endpoint is set; then nothing is ever sent. Switching it off later asks the endpoint to
/// delete every event sent under this browser's random id (POST /forget), then drops the id.
///
/// With an endpoint, players who join are randomly and
/// permanently given one of two bosses, without being told which:
///   a30  the 3.0 boss (league v8) under the old special rule
///   b31  the 3.1 boss (league v10, shipped) under the 3.1 rule
/// Players who decline, or never answer, get the shipped 3.1 boss.
///
/// For each finished Fight-mode fight of a participant, one anonymous event is sent: the boss
/// arm, the result, its length, HP left, the phase reached, damage taken per phase, and how
/// fast the player dashed after the boss's wind-ups. After fights 1, 3 and 6 the game pauses
/// for two 1-to-5 questions (fair? fight again?). No names, no free text, no IP address stored
/// by the endpoint (study/worker.js). The id is a random string kept in this browser.
///
/// Test hook: ?arm=a or ?arm=b in the page URL (or -studyArm a|b) forces the arm; events are
/// then marked forced=1 so they can be left out of the analysis.
/// </summary>
public class Study : MonoBehaviour
{
    public const string Build = "3.1-study1";
    const string KeyForget = "study.forget";       // a withdrawn id whose deletion the endpoint has not confirmed yet
    const string KeyDecision = "study.decision";   // "" (not asked), "join", "decline"
    const string KeySid = "study.sid";
    const string KeyArm = "study.arm";
    const string KeyFights = "study.fights";
    static readonly int[] SurveyAfter = { 1, 3, 6 };

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern string NemesisStudyUrl();
    [DllImport("__Internal")] static extern string NemesisPageQuery();
#else
    static string NemesisStudyUrl() => Arg("-studyUrl") ?? "";
    static string NemesisPageQuery() => Arg("-studyArm") is string a ? "arm=" + a : "";
#endif

    static string Arg(string n)
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, n);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static Study Instance { get; private set; }
    public static bool Joined => Instance != null && Instance.decision == "join";
    public static bool SurveyOpen => Instance != null && Instance.surveyOpen;
    RectTransform surveyRoot;

    /// The player's choice: "" (not asked yet), "join" or "decline". Works with or without an endpoint.
    public static string Decision => Instance != null ? Instance.decision : (cachedDecision ??= PlayerPrefs.GetString(KeyDecision, ""));
    static string cachedDecision;   // read once: PlayerPrefs is slow to read every frame on the web

    /// The consent card and the Settings switch only show when the study is actually on (an endpoint is
    /// set). Asking for consent to send data that nothing sends would be misleading.
    public static bool Available => Instance != null;

    /// Opt in or out (home screen, Settings). Opting out of a previous opt-in asks the endpoint to
    /// delete what was sent.
    public static void SetConsent(bool join)
    {
        if (Instance != null) { Instance.Decide(join); return; }
        bool wasJoined = PlayerPrefs.GetString(KeyDecision, "") == "join";
        cachedDecision = join ? "join" : "decline";
        PlayerPrefs.SetString(KeyDecision, cachedDecision);
        if (!join && wasJoined) { PlayerPrefs.DeleteKey(KeySid); PlayerPrefs.DeleteKey(KeyArm); }
        PlayerPrefs.Save();
    }

    string url, decision, sid, arm, forcedArm;
    int fights;
    BossAgent boss;
    ModelAsset shippedBoss, oldBoss;

    // Per-fight measurements
    float[] dmgByPhase = new float[3];
    int teles, specials, telesDashed, dashes;
    readonly List<float> reactMs = new List<float>();
    bool windowOpen; float windowStart;
    float fightStart;

    // Outgoing events, kept until the endpoint accepts them
    readonly List<string> queue = new List<string>();
    bool sending;

    // UI
    CanvasGroup surveyGroup;
    readonly Image[][] scaleDots = new Image[2][];
    int[] answers = { 0, 0 };
    bool surveyOpen; int surveyFight; float savedTimeScale = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        foreach (var f in new[] { "-nemesisEval", "-nemesisTrain", "-nemesisRecord" })
            if (System.Array.IndexOf(args, f) >= 0) return;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        string url = "";
        try { url = NemesisStudyUrl() ?? ""; } catch (System.Exception) { }
        url = url.Trim();
        if (!url.StartsWith("https://") && !url.StartsWith("http://127.0.0.1") && !url.StartsWith("http://localhost")) return;
        var b = FindObjectOfType<BossAgent>();
        if (b == null) return;
        var old = Resources.Load<ModelAsset>("Study/BossAgent30");
        if (old == null) { Debug.LogError("[Study] Resources/Study/BossAgent30 missing; study off"); return; }
        Instance = new GameObject("Study").AddComponent<Study>();
        Instance.url = url.TrimEnd('/');
        Instance.boss = b;
        Instance.shippedBoss = b.modelAsset;
        Instance.oldBoss = old;
    }

    void Start()
    {
        decision = PlayerPrefs.GetString(KeyDecision, "");
        fights = PlayerPrefs.GetInt(KeyFights, 0);
        string q = "";
        try { q = NemesisPageQuery() ?? ""; } catch (System.Exception) { }
        foreach (var part in q.TrimStart('?').Split('&'))
            if (part == "arm=a") forcedArm = "a30"; else if (part == "arm=b") forcedArm = "b31";

        BossAgent.TelegraphStarted += OnTelegraph;
        PlayerController.HumanDashed += OnDash;
        CombatEvents.Hit += OnHit;
        EpisodeStats.Ended += OnEnded;
        GameFlow.ModeChanged += ResetFight;

        BuildUi();
        if (decision == "join") ApplyArm();
        string pending = PlayerPrefs.GetString(KeyForget, "");     // a deletion that did not get through last time
        if (pending.Length > 0) StartCoroutine(PostForget(pending));
        ResetFight();
        Debug.Log($"[Study] endpoint set, decision='{decision}', arm={(arm ?? "-")}");
    }

    void OnDestroy()
    {
        BossAgent.TelegraphStarted -= OnTelegraph;
        PlayerController.HumanDashed -= OnDash;
        CombatEvents.Hit -= OnHit;
        EpisodeStats.Ended -= OnEnded;
        GameFlow.ModeChanged -= ResetFight;
    }

    // ── Joining and the boss arm ───────────────────────────────────────────
    void Decide(bool join)
    {
        if (!join && decision == "join") Forget();
        decision = join ? "join" : "decline";
        PlayerPrefs.SetString(KeyDecision, decision);
        PlayerPrefs.Save();
        if (join) ApplyArm();
        else { arm = null; BossAgent.LegacySpecial = false; boss.SetModel(shippedBoss); }
        ResetFight();
        Debug.Log($"[Study] decision={decision} arm={(arm ?? "-")}");
    }

    void ApplyArm()
    {
        sid = PlayerPrefs.GetString(KeySid, "");
        if (sid.Length == 0)
        {
            sid = System.Guid.NewGuid().ToString("N").Substring(0, 16);
            PlayerPrefs.SetString(KeySid, sid);
        }
        arm = PlayerPrefs.GetString(KeyArm, "");
        if (arm != "a30" && arm != "b31")
        {
            arm = UnityEngine.Random.value < 0.5f ? "a30" : "b31";
            PlayerPrefs.SetString(KeyArm, arm);
        }
        PlayerPrefs.Save();
        string use = forcedArm ?? arm;
        BossAgent.LegacySpecial = use == "a30";
        boss.SetModel(use == "a30" ? oldBoss : shippedBoss);
    }

    // ── Measurements (notification only, nothing feeds back into the fight) ─
    void ResetFight()
    {
        dmgByPhase = new float[3];
        teles = specials = telesDashed = dashes = 0;
        reactMs.Clear();
        windowOpen = false;
        fightStart = Time.time;
    }

    void OnTelegraph(bool special)
    {
        if (!Joined || !GameFlow.HumanMode) return;
        teles++;
        if (special) specials++;
        windowOpen = true;
        windowStart = Time.time;
    }

    void OnDash()
    {
        if (!Joined || !GameFlow.HumanMode) return;
        dashes++;
        if (windowOpen)
        {
            reactMs.Add((Time.time - windowStart) * 1000f);
            telesDashed++;
            windowOpen = false;
        }
    }

    void OnHit(Vector3 pos, float dmg, bool byBoss, bool special)
    {
        if (!Joined || !GameFlow.HumanMode || !byBoss) return;
        dmgByPhase[Mathf.Clamp(boss.currentPhase, 0, 2)] += dmg;
    }

    void FixedUpdate()
    {
        // The dash window of a wind-up closes when the swing is over.
        if (windowOpen && boss.currentBossState != BossAgent.BossState.Telegraph &&
            boss.currentBossState != BossAgent.BossState.Attack)
            windowOpen = false;
    }

    void OnEnded(EpisodeResult r)
    {
        if (!Joined || !GameFlow.HumanMode || GameFlow.StartScreenOpen) { ResetFight(); return; }
        fights++;
        PlayerPrefs.SetInt(KeyFights, fights);
        PlayerPrefs.Save();

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        reactMs.Sort();
        float median = reactMs.Count == 0 ? -1f : reactMs[reactMs.Count / 2];
        var sb = new StringBuilder();
        sb.Append("{\"kind\":\"fight\"");
        Common(sb);
        sb.Append(",\"n\":").Append(fights);
        sb.Append(",\"outcome\":\"").Append(r.outcome).Append('"');
        sb.Append(",\"dur\":").Append(r.duration.ToString("F1", inv));
        sb.Append(",\"boss_hp\":").Append(r.bossHP.ToString("F0", inv));
        sb.Append(",\"player_hp\":").Append(Mathf.Max(0f, r.playerHP).ToString("F0", inv));
        sb.Append(",\"phase\":").Append(r.finalPhase);
        sb.Append(",\"dmg_p\":[").Append(dmgByPhase[0].ToString("F0", inv)).Append(',')
          .Append(dmgByPhase[1].ToString("F0", inv)).Append(',').Append(dmgByPhase[2].ToString("F0", inv)).Append(']');
        sb.Append(",\"swings\":").Append(r.bossSwings);
        sb.Append(",\"hits\":").Append(r.bossHits);
        sb.Append(",\"specials\":").Append(specials);
        sb.Append(",\"dashes\":").Append(dashes);
        sb.Append(",\"teles\":").Append(teles);
        sb.Append(",\"teles_dashed\":").Append(telesDashed);
        sb.Append(",\"react_med_ms\":").Append(median.ToString("F0", inv));
        sb.Append('}');
        Enqueue(sb.ToString());
        ResetFight();

        if (System.Array.IndexOf(SurveyAfter, fights) >= 0) OpenSurvey(fights);
    }

    void Common(StringBuilder sb)
    {
        sb.Append(",\"v\":1,\"build\":\"").Append(Build).Append('"');
        sb.Append(",\"sid\":\"").Append(sid).Append('"');
        sb.Append(",\"arm\":\"").Append(forcedArm ?? arm).Append('"');
        sb.Append(",\"forced\":").Append(forcedArm != null ? 1 : 0);
        sb.Append(",\"touch\":").Append(TouchControls.Active ? 1 : 0);
    }

    /// Withdrawal: ask the endpoint to delete this id's events, then drop the id and the arm, so a
    /// later opt-in starts as a new anonymous participant.
    void Forget()
    {
        string old = PlayerPrefs.GetString(KeySid, "");
        queue.Clear();
        PlayerPrefs.DeleteKey(KeySid);
        PlayerPrefs.DeleteKey(KeyArm);
        if (old.Length > 0) PlayerPrefs.SetString(KeyForget, old);   // kept until the endpoint confirms
        PlayerPrefs.Save();
        sid = null; arm = null;
        if (old.Length > 0) StartCoroutine(PostForget(old));
    }

    /// Waits for any send already in flight (so the delete cannot overtake it), then asks the endpoint
    /// to delete. If it fails, the id stays in PlayerPrefs and is retried on the next launch.
    System.Collections.IEnumerator PostForget(string oldSid)
    {
        while (sending) yield return null;
        string body = "{\"sid\":\"" + oldSid + "\"}";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using (var req = new UnityWebRequest(url + "/forget", "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "text/plain");
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    if (PlayerPrefs.GetString(KeyForget, "") == oldSid) { PlayerPrefs.DeleteKey(KeyForget); PlayerPrefs.Save(); }
                    Debug.Log("[Study] deletion request accepted");
                    yield break;
                }
                Debug.LogWarning($"[Study] deletion request failed ({req.error}), retrying");
            }
            yield return new WaitForSecondsRealtime(5f);
        }
    }

    // ── Sending ────────────────────────────────────────────────────────────
    void Enqueue(string json)
    {
        queue.Add(json);
        if (queue.Count > 50) queue.RemoveAt(0);
        if (!sending) StartCoroutine(Send());
    }

    System.Collections.IEnumerator Send()
    {
        sending = true;
        while (queue.Count > 0)
        {
            int n = queue.Count;
            string body = "{\"events\":[" + string.Join(",", queue.GetRange(0, n)) + "]}";
            using (var req = new UnityWebRequest(url + "/e", "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "text/plain");   // a "simple" CORS request: no preflight
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    queue.RemoveRange(0, Mathf.Min(n, queue.Count));   // Forget() may have emptied it meanwhile
                    Debug.Log($"[Study] sent {n} event(s)");
                }
                else
                {
                    Debug.LogWarning($"[Study] send failed ({req.error}); will retry after the next fight");
                    break;
                }
            }
        }
        sending = false;
    }

    // ── UI ─────────────────────────────────────────────────────────────────
    void BuildUi()
    {
        var canvas = UiKit.MakeCanvas(transform, "StudyCanvas", 95);
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        var rt = (RectTransform)canvas.transform;

        const float W = 620f;

        // Survey, centred, shown between fights.
        var s = UiKit.Card(rt, "StudySurvey", new Vector2(0.5f, 0.5f), new Vector2(0, 0), new Vector2(W, 300),
                           new Color(0.06f, 0.07f, 0.10f, 0.95f));
        surveyRoot = (RectTransform)s.parent;
        surveyGroup = surveyRoot.gameObject.AddComponent<CanvasGroup>();
        UiKit.Label(s, "TWO QUICK QUESTIONS", 20, new Vector2(0, -26), new Vector2(W, 28), TextAlignmentOptions.Center, 10f);
        Question(s, 0, "Did that fight feel fair?", "not at all", "completely", -78);
        Question(s, 1, "Would you fight this boss again?", "no", "right now", -158);
        SmallButton(s, "SEND", new Vector2(W * 0.5f - 86, -240), SubmitSurvey, true);
        SmallButton(s, "SKIP", new Vector2(W * 0.5f + 6, -240), () => CloseSurvey(false), false);
        surveyGroup.alpha = 0f; surveyGroup.blocksRaycasts = false;
    }

    void Question(RectTransform s, int qi, string text, string lo, string hi, float y)
    {
        UiKit.Label(s, text, 16, new Vector2(0, y), new Vector2(620, 22), TextAlignmentOptions.Center);
        scaleDots[qi] = new Image[5];
        for (int i = 0; i < 5; i++)
        {
            int v = i + 1;
            var b = UiKit.Card(s, "Q" + qi + "_" + v, new Vector2(0, 1), new Vector2(190 + i * 50, y - 30), new Vector2(40, 34));
            var fill = b.parent.GetChild(0).GetComponent<Image>();
            scaleDots[qi][i] = fill;
            var hit = b.parent.GetComponent<Image>(); hit.raycastTarget = true;
            b.parent.gameObject.AddComponent<Button>().onClick.AddListener(() => Answer(qi, v));
            UiKit.Label(b, v.ToString(), 16, new Vector2(0, -6), new Vector2(40, 22), TextAlignmentOptions.Center);
        }
        UiKit.Label(s, lo, 13, new Vector2(80, y - 40), new Vector2(104, 16), TextAlignmentOptions.Right, 1f, UiKit.Faint);
        UiKit.Label(s, hi, 13, new Vector2(446, y - 40), new Vector2(110, 16), TextAlignmentOptions.Left, 1f, UiKit.Faint);
    }

    void SmallButton(RectTransform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick, bool primary)
    {
        var b = UiKit.Card(parent, label, new Vector2(0, 1), pos, new Vector2(80, 34));
        var fill = b.parent.GetChild(0).GetComponent<Image>();
        if (primary) fill.color = new Color(0.55f, 0.85f, 1f, 0.22f);
        var hit = b.parent.GetComponent<Image>(); hit.raycastTarget = true;
        var btn = b.parent.gameObject.AddComponent<Button>();
        btn.targetGraphic = fill;
        btn.onClick.AddListener(onClick);
        UiKit.Label(b, label, 13, new Vector2(0, -9), new Vector2(80, 16), TextAlignmentOptions.Center, 4f);
    }

    void Answer(int q, int v)
    {
        answers[q] = v;
        for (int i = 0; i < 5; i++)
            scaleDots[q][i].color = i + 1 == v ? new Color(0.55f, 0.85f, 1f, 0.45f) : UiKit.CardFill;
    }

    void OpenSurvey(int fight)
    {
        surveyOpen = true;
        surveyFight = fight;
        answers = new[] { 0, 0 };
        for (int q = 0; q < 2; q++) for (int i = 0; i < 5; i++) scaleDots[q][i].color = UiKit.CardFill;
        savedTimeScale = Time.timeScale;
        Time.timeScale = 0f;                 // the next fight waits for the answer
        PlayerController.InputBlocked = true;
    }

    void SubmitSurvey()
    {
        if (answers[0] == 0 || answers[1] == 0) return;
        CloseSurvey(true);
    }

    void CloseSurvey(bool send)
    {
        if (!surveyOpen) return;
        surveyOpen = false;
        Time.timeScale = 1f;   // not the saved value: a hit-stop may have been running when the fight ended
        PlayerController.InputBlocked = GameFlow.StartScreenOpen;
        var sb = new StringBuilder();
        sb.Append("{\"kind\":\"survey\"");
        Common(sb);
        sb.Append(",\"n\":").Append(surveyFight);
        sb.Append(",\"fair\":").Append(send ? answers[0] : 0);
        sb.Append(",\"again\":").Append(send ? answers[1] : 0);
        sb.Append('}');
        if (decision == "join" && !string.IsNullOrEmpty(sid)) Enqueue(sb.ToString());   // not after a withdrawal
        boss.ResetEpisode();   // fresh fight after the pause
        ResetFight();
    }

    void Update()
    {
        surveyRoot.localScale = Vector3.one * UiKit.Fit(620f, 300f);

        surveyGroup.alpha = Mathf.Lerp(surveyGroup.alpha, surveyOpen ? 1f : 0f, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
        surveyGroup.blocksRaycasts = surveyOpen;

        if (surveyOpen)
        {
            // Keyboard: 1 to 5 answers the first unanswered question, Enter sends, Backspace skips.
            for (int v = 1; v <= 5; v++)
                if (Input.GetKeyDown(KeyCode.Alpha0 + v) || Input.GetKeyDown(KeyCode.Keypad0 + v))
                    Answer(answers[0] == 0 ? 0 : 1, v);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) SubmitSurvey();
            else if (Input.GetKeyDown(KeyCode.Backspace)) CloseSurvey(false);
        }
    }
}
