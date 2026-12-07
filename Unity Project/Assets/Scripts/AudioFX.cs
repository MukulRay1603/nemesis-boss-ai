using UnityEngine;

/// <summary>
/// Sound and music, built at runtime from clips in Resources/Audio (synthesized by
/// tools/make_audio.py, no downloaded assets). Listens only: it reads notification events and
/// the boss's public state, and never touches game logic or UnityEngine.Random.
/// Skipped in -nemesisEval and -nemesisTrain runs, and with -noAudio.
///
///   boss       wind-up (separate sound for the special), swing, dodge
///   player     swing, dash (human and RL hunter)
///   hits       on the player, the special on the player, on the boss
///   phases     a boom on each phase change; music gets more intense with the phase
///   end        a sting when the fight is won or lost (from the player's side)
///   music      two 32 s loops in the same key: a base layer, and an intensity layer faded in
///              by phase (phase 1 half, phase 3 full); quieter behind the start screen
/// Music and Sound can be switched off in the settings menu; the choice is kept (PlayerPrefs).
/// </summary>
public class AudioFX : MonoBehaviour
{
    const string KeyMusic = "audio.music", KeySfx = "audio.sfx";
    public static bool MusicOn { get; private set; } = true;
    public static bool SfxOn { get; private set; } = true;
    public static event System.Action Changed;

    static AudioFX instance;
    BossAgent boss;
    PlayerController player;
    AudioSource[] sfx;                 // small pool, so a pitch change never alters a sound already playing
    int nextSfx;
    AudioSource musicBase, musicHigh;

    // Blade hum: one quiet loop per fighter; louder and higher while the blade moves fast.
    class Hum { public FighterAnimator anim; public AudioSource src; public Vector3 last; public float speed; public float basePitch; }
    readonly Hum[] hums = new Hum[2];
    AudioClip windup, windupSpecial, bossSwing, bossDodge, hitPlayer, hitSpecial, playerSwing, hitBoss, dash,
              phaseUp, win, lose, click;
    BossAgent.BossState lastState;
    int lastPhase, lastPlayerState;
    float highLevel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        foreach (var f in new[] { "-nemesisEval", "-nemesisTrain", "-noAudio" })
            if (System.Array.IndexOf(args, f) >= 0) return;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        var b = FindObjectOfType<BossAgent>();
        if (b == null || b.player == null) return;
        instance = new GameObject("AudioFX").AddComponent<AudioFX>();
        instance.boss = b;
        instance.player = b.player.GetComponent<PlayerController>();
    }

    public static void SetMusic(bool on) { MusicOn = on; PlayerPrefs.SetInt(KeyMusic, on ? 1 : 0); PlayerPrefs.Save(); Changed?.Invoke(); }
    public static void SetSfx(bool on) { SfxOn = on; PlayerPrefs.SetInt(KeySfx, on ? 1 : 0); PlayerPrefs.Save(); Changed?.Invoke(); }
    public static void Click() { if (instance != null) instance.Play(instance.click, 0.4f); }

    static AudioClip Load(string n)
    {
        var c = Resources.Load<AudioClip>("Audio/" + n);
        if (c == null) Debug.LogWarning("[Audio] missing clip " + n);
        return c;
    }

    void Start()
    {
        MusicOn = PlayerPrefs.GetInt(KeyMusic, 1) == 1;
        SfxOn = PlayerPrefs.GetInt(KeySfx, 1) == 1;
        if (FindObjectOfType<AudioListener>() == null)
            (Camera.main != null ? Camera.main.gameObject : gameObject).AddComponent<AudioListener>();

        windup = Load("boss_windup"); windupSpecial = Load("boss_windup_special");
        bossSwing = Load("boss_swing"); bossDodge = Load("boss_dodge");
        hitPlayer = Load("hit_player"); hitSpecial = Load("hit_special");
        playerSwing = Load("player_swing"); hitBoss = Load("hit_boss"); dash = Load("dash");
        phaseUp = Load("phase_up"); win = Load("win"); lose = Load("lose"); click = Load("ui_click");

        sfx = new AudioSource[8];
        for (int i = 0; i < sfx.Length; i++) { sfx[i] = gameObject.AddComponent<AudioSource>(); sfx[i].playOnAwake = false; }
        musicBase = MusicSource(Load("music_base"));
        musicHigh = MusicSource(Load("music_intensity"));
        var humClip = Load("blade_hum");
        for (int i = 0; i < 2; i++)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.clip = humClip; s.loop = true; s.playOnAwake = false; s.volume = 0f;
            hums[i] = new Hum { src = s, basePitch = i == 0 ? 0.85f : 1.1f };   // boss lower, player higher
        }
        // Browsers decode audio in the background: the music starts once both loops are loaded,
        // scheduled on the same DSP time so the two layers stay in step.
        musicBase.clip?.LoadAudioData();
        musicHigh.clip?.LoadAudioData();

        BossAgent.TelegraphStarted += OnTelegraph;
        PlayerController.Swung += OnPlayerSwing;
        CombatEvents.Hit += OnHit;
        EpisodeStats.Ended += OnEnded;
        lastState = boss.currentBossState;
        Debug.Log($"[Audio] ready, music {(MusicOn ? "on" : "off")}, sound {(SfxOn ? "on" : "off")}");
    }

    AudioSource MusicSource(AudioClip c)
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.clip = c;
        s.loop = true;
        s.playOnAwake = false;
        s.volume = 0f;
        return s;
    }

    void OnDestroy()
    {
        BossAgent.TelegraphStarted -= OnTelegraph;
        PlayerController.Swung -= OnPlayerSwing;
        CombatEvents.Hit -= OnHit;
        EpisodeStats.Ended -= OnEnded;
    }

    void Play(AudioClip c, float vol, float pitch = 1f)
    {
        if (!SfxOn || c == null || sfx == null) return;
        if (c.loadState != AudioDataLoadState.Loaded) { c.LoadAudioData(); return; }   // still decoding: skip once
        var src = sfx[nextSfx];
        nextSfx = (nextSfx + 1) % sfx.Length;
        // Slow motion behind the menus: effects drop in pitch and level with the time ramp.
        float cine = TimeDirector.Cinematic;
        src.pitch = pitch * Mathf.Lerp(1f, 0.62f, cine);
        src.volume = vol * Mathf.Lerp(1f, 0.55f, cine);
        src.clip = c;
        src.Play();
    }

    // Small, deterministic pitch variation so repeated hits do not sound identical (no UnityEngine.Random).
    int variation;
    float Vary(float amount) => 1f + amount * (((variation++ * 7919) % 9) / 4f - 1f);

    void OnTelegraph(bool special) => Play(special ? windupSpecial : windup, special ? 0.6f : 0.4f, special ? 1f : Vary(0.04f));
    void OnPlayerSwing() => Play(playerSwing, 0.3f, Vary(0.06f));

    void OnHit(Vector3 pos, float dmg, bool byBoss, bool special)
    {
        if (byBoss) Play(special ? hitSpecial : hitPlayer, special ? 0.85f : 0.7f, special ? 1f : Vary(0.05f));
        else Play(hitBoss, 0.6f, Vary(0.05f));
    }

    void OnEnded(EpisodeResult r)
    {
        if (GameFlow.StartScreenOpen) return;
        bool playerWon = r.outcome == "PLAYER_WIN";
        if (GameFlow.HumanMode) Play(playerWon ? win : lose, 0.55f);
        else Play(playerWon ? lose : win, 0.35f);   // Watch: the boss's side, quieter
    }

    bool musicStarted;

    void UpdateHums()
    {
        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
        for (int i = 0; i < 2; i++)
        {
            var h = hums[i];
            if (h.anim == null)
            {
                h.anim = (i == 0 ? boss.gameObject : player.gameObject).GetComponent<FighterAnimator>();
                if (h.anim == null || h.anim.hand == null) continue;    // VisualFX attaches it a frame after start
                h.last = h.anim.hand.TransformPoint(0f, 1.2f, 0f);
            }
            if (h.src.clip == null) continue;
            if (!h.src.isPlaying && h.src.clip.loadState == AudioDataLoadState.Loaded) h.src.Play();
            Vector3 tip = h.anim.hand.TransformPoint(0f, 1.2f, 0f);   // blade tip
            float v = Time.timeScale > 0f ? (tip - h.last).magnitude / dt : 0f;
            h.last = tip;
            h.speed = Mathf.Lerp(h.speed, v, 1f - Mathf.Exp(-18f * dt));
            float k = Mathf.Clamp01(h.speed / 14f);
            h.src.volume = SfxOn ? 0.03f + 0.17f * k : 0f;
            h.src.pitch = h.basePitch * (1f + 0.3f * k) * Mathf.Lerp(1f, 0.62f, TimeDirector.Cinematic);
        }
    }

    void Update()
    {
        bool loaded = musicBase.clip != null && musicHigh.clip != null &&
            musicBase.clip.loadState == AudioDataLoadState.Loaded && musicHigh.clip.loadState == AudioDataLoadState.Loaded;
        if (!musicStarted && (loaded || Time.realtimeSinceStartup > 12f))   // fallback if load state is never reported
        {
            double at = AudioSettings.dspTime + 0.1;
            musicBase.PlayScheduled(at);
            musicHigh.PlayScheduled(at);
            musicStarted = true;
            Debug.Log("[Audio] music started");
        }
        if (Input.GetKeyDown(KeyCode.M) && !Study.SurveyOpen) SetMusic(!MusicOn);

        // Boss state changes: swing and dodge sounds.
        var s = boss.currentBossState;
        if (s != lastState)
        {
            if (s == BossAgent.BossState.Attack) Play(bossSwing, boss.LastAction == 3 ? 0.55f : 0.38f, boss.LastAction == 3 ? 0.8f : Vary(0.05f));
            else if (s == BossAgent.BossState.Dodge) Play(bossDodge, 0.4f);
            lastState = s;
        }
        UpdateHums();

        // Dashes (state 4), for the human and for the RL hunter.
        int ps = player.StateIndex;
        if (ps != lastPlayerState)
        {
            if (ps == 4) Play(dash, 0.45f, Vary(0.04f));
            lastPlayerState = ps;
        }
        // Phase changes.
        int ph = boss.currentPhase;
        if (ph > lastPhase) Play(phaseUp, 0.7f);
        lastPhase = ph;

        // Music: base always, intensity by phase; quieter behind the start screen.
        float master = MusicOn ? (GameFlow.StartScreenOpen ? 0.26f : SettingsMenu.IsOpen ? 0.2f : 0.34f) : 0f;
        float target = ph == 0 ? 0f : ph == 1 ? 0.55f : 1f;
        highLevel = Mathf.MoveTowards(highLevel, target, Time.unscaledDeltaTime * 0.5f);
        float k = 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime);
        musicBase.volume = Mathf.Lerp(musicBase.volume, master, k);
        musicHigh.volume = Mathf.Lerp(musicHigh.volume, master * highLevel, k);
    }
}
