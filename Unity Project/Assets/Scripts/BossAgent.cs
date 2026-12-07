using Unity.Sentis;
using UnityEngine;

public class BossAgent : MonoBehaviour
{
    // ── Inspector ──────────────────────────────────────────────────────────
    [Header("References")]
    public Transform player;
    public ModelAsset modelAsset;

    [Header("Stats")]
    public float bossHP = 300f;
    public float maxHP = 300f;

    [Header("Combat Tuning")]
    public float attackRange = 2.4f;
    public float attackDamage = 8f;
    public float moveSpeed = 3.0f;
    public float dodgeSpeed = 6.0f;

    [Header("Timing (seconds)")]
    public float idleDuration = 0.35f;
    public float telegraphDuration = 0.45f;
    public float attackDuration = 0.30f;
    public float recoveryDuration = 0.85f;
    public float dodgeDuration = 0.50f;

    // ── State machine ──────────────────────────────────────────────────────
    public enum BossState { Idle, Telegraph, Attack, Recovery, Dodge }
    public BossState currentBossState { get; private set; } = BossState.Idle;

    private float stateTimer = 0f;
    private int pendingAction = 0;
    private int lastAction = 0;
    private bool hasHitThisAttack = false;   // ← ONE hit per swing

    private float bossStamina = 100f;
    private float maxStamina = 100f;
    // D-019 (3.1): the special costs this much stamina when its wind-up starts, hit or miss,
    // in every phase. Before 3.1 it cost 20 and only on a hit, and phase 3 skipped the check.
    // -specialCost N overrides it (20 with -legacySpecial 1 restores the old rule for old evals).
    public static float SpecialCost = 30f;
    public static bool LegacySpecial = false;

    /// Notification only (player study): a wind-up started; true for the special attack.
    public static event System.Action<bool> TelegraphStarted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ReadSpecialArgs()
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, "-specialCost");
        if (i >= 0 && i + 1 < args.Length &&
            float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float,
                           System.Globalization.CultureInfo.InvariantCulture, out float c))
            SpecialCost = c;
        i = System.Array.IndexOf(args, "-legacySpecial");
        LegacySpecial = i >= 0 && i + 1 < args.Length && args[i + 1] == "1";
        if (i >= 0 || SpecialCost != 30f)
            Debug.Log($"[Boss] special rule: {(LegacySpecial ? "legacy (20 on hit, free in phase 3)" : $"{SpecialCost} stamina at wind-up")}");
    }
    private float episodeTime = 0f;
    private float maxEpisodeTime = 90f;

    // ── Phase system ───────────────────────────────────────────────────────
    public int currentPhase { get; private set; } = 0;
    private int previousPhase = 0;
    private float phaseSpeedMult = 1f;
    private bool phase2Triggered = false;
    private float pulseTimer = 0f;
    private bool isPulsing = false;

    private Renderer bossRenderer;
    private Material bossMat;
    private static readonly Color Phase0Color = Color.white;
    private static readonly Color Phase1Color = new Color(1f, 0.45f, 0f);
    private static readonly Color Phase2Color = new Color(0.6f, 0f, 0f);

    // ── Components ─────────────────────────────────────────────────────────
    private Rigidbody rb;
    private Rigidbody playerRb;
    private PlayerController playerController;

    // ── Sentis ─────────────────────────────────────────────────────────────
    private Model m_RuntimeModel;
    private IWorker m_Worker;
    private bool m_Ready = false;
    private const int BASE_OBS = 14;
    // 14 for v3/v4 models; 18 for models that also read the opponent profile (v5).
    // Taken from the model's obs_0 input, or from TrainingObsSize when an external trainer drives the boss.
    public int ObsSize { get; private set; } = BASE_OBS;
    public static int TrainingObsSize = BASE_OBS;
    public PlayerProfile Profile { get; } = new PlayerProfile();
    public bool UsesProfile => ObsSize >= BASE_OBS + 4;
    public bool UsesDashInfo => ObsSize >= BASE_OBS + 6;

    private System.Diagnostics.Stopwatch m_SW = new System.Diagnostics.Stopwatch();

    // Set by EvalRunner before Start(). Null = use GPUCompute, or CPU when there is no GPU device.
    public static BackendType? BackendOverride = null;
    public BackendType ActiveBackend { get; private set; }

    // Set by EvalRunner: seeds the model's Multinomial sampling so runs can be repeated.
    // Null = Sentis default (unseeded System.Random), which is what normal play uses.
    public static int? PolicySeed = null;

    // Set by BossDebugOverlay: also read the policy's softmax so the overlay can show it.
    public static bool CaptureProbs = false;

    // Set by EvalRunner for ablations: keep the same boss body (FSM, timings, phases) but replace
    // the policy's choice. "random" = uniform over unmasked actions, "attack" = always action 1.
    // The network still runs every decision so timings stay comparable.
    public static string PolicyOverride = null;

    // Set by TrainingBridge: the external trainer picks the action instead of the ONNX model.
    public delegate int ExternalPolicyFn(float[] obs, float[] mask);
    public static ExternalPolicyFn ExternalPolicy = null;
    private System.Random m_AblationRng;
    public float[] LastProbs { get; } = new float[4];
    public float[] LastMask { get; } = { 1f, 1f, 1f, 1f };
    public int Decisions { get; private set; }
    public double LastInferenceMs { get; private set; }
    private string m_ProbsOutput;

    // Wall-clock time of every policy call (tensor build + Execute + readback), in milliseconds.
    public static readonly System.Collections.Generic.List<double> InferenceMs =
        new System.Collections.Generic.List<double>(100000);

    // Per-episode counters for evaluation
    private int m_Swings = 0;
    private int m_Hits = 0;
    private int[] m_ActionCounts = new int[4];

    // Read-only view for the debug overlay
    public int LastAction => lastAction;
    public float Stamina => bossStamina;
    public float StateTimeLeft => stateTimer;
    public float EpisodeTime => episodeTime;

    private int m_Count = 0;

    // ──────────────────────────────────────────────────────────────────────
    void Start()
    {
        rb = GetComponent<Rigidbody>();
        bossRenderer = GetComponent<Renderer>();
        if (bossRenderer != null) bossMat = bossRenderer.material;

        if (player != null)
        {
            playerRb = player.GetComponent<Rigidbody>();
            playerController = player.GetComponent<PlayerController>();
        }

        if (modelAsset == null) { Debug.LogError("[Boss] No ModelAsset!"); return; }
        LoadModel();
        ResetEpisode();
    }

    /// Player study (Study.cs): swap the policy at runtime and start a fresh fight.
    public void SetModel(ModelAsset asset)
    {
        if (asset == null || asset == modelAsset && m_Ready) return;
        modelAsset = asset;
        m_Worker?.Dispose();
        m_Ready = false;
        m_ProbsOutput = null;
        LoadModel();
        ResetEpisode();
    }

    void LoadModel()
    {
        m_RuntimeModel = ModelLoader.Load(modelAsset);
        foreach (var layer in m_RuntimeModel.layers)
        {
            if (PolicySeed.HasValue && layer is Unity.Sentis.Layers.RandomLayer rnd)
            {
                rnd.hasSeed = true;
                rnd.seed = PolicySeed.Value;
                rnd.ResetSeed();
            }
            if (CaptureProbs && layer is Unity.Sentis.Layers.Softmax)
                m_ProbsOutput = layer.name;
        }
        if (m_ProbsOutput != null) m_RuntimeModel.AddOutput(m_ProbsOutput);
        ObsSize = ReadObsSize(m_RuntimeModel);
        if (ExternalPolicy != null) ObsSize = TrainingObsSize;
        // GPUCompute needs compute shaders (absent with -nographics and in browsers); the model is tiny,
        // so the CPU backend is the safe fallback.
        ActiveBackend = BackendOverride ??
            (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null ||
             !SystemInfo.supportsComputeShaders || Application.platform == RuntimePlatform.WebGLPlayer
                ? BackendType.CPU : BackendType.GPUCompute);
        m_Worker = WorkerFactory.CreateWorker(ActiveBackend, m_RuntimeModel);
        m_Ready = true;
        Debug.Log($"[Boss] Sentis loaded on {ActiveBackend} ({modelAsset.name}). Ready.");
    }

    // ──────────────────────────────────────────────────────────────────────
    public void ResetEpisode()
    {
        transform.position = new Vector3(0f, 1f, 6f);
        transform.localScale = Vector3.one;

        if (player != null)
        {
            player.position = new Vector3(0f, 1f, -6f);
            playerController = playerController ?? player.GetComponent<PlayerController>();
            playerController?.ResetState();
        }

        bossHP = maxHP;
        bossStamina = maxStamina;
        episodeTime = 0f;
        lastAction = 0;
        pendingAction = 0;
        stateTimer = 0f;
        hasHitThisAttack = false;
        currentPhase = 0;
        previousPhase = 0;
        phase2Triggered = false;
        isPulsing = false;
        phaseSpeedMult = 1f;
        recoveryDuration = 0.85f;   // reset to base in case phase 2 shortened it
        Profile.Reset();
        m_Swings = 0;
        m_Hits = 0;
        m_ActionCounts = new int[4];

        SetBossState(BossState.Idle);

        if (rb != null) { rb.velocity = rb.angularVelocity = Vector3.zero; }
        ApplyPhaseColor(0);
    }

    // ──────────────────────────────────────────────────────────────────────
    void FixedUpdate()
    {
        if (!m_Ready || player == null) return;

        episodeTime += Time.fixedDeltaTime;
        stateTimer -= Time.fixedDeltaTime;

        UpdatePhase();
        HandlePulse();
        RunStateMachine();
        Profile.Step(transform.position, player.position,
                     playerController != null ? playerController.StateIndex : 0, Time.fixedDeltaTime);

        float pHP = playerController != null ? playerController.playerHP : 0f;
        bool bossWins = pHP <= 0f;
        bool plWins = bossHP <= 0f;
        bool timeout = episodeTime >= maxEpisodeTime;

        if (bossWins || plWins || timeout)
        {
            string outcome = bossWins ? "BOSS_WIN" : plWins ? "PLAYER_WIN" : "TIMEOUT";
            Debug.Log($"RESULT|RL|{outcome}|{episodeTime:F1}|{bossHP:F1}|{pHP:F1}|{currentPhase}");
            EpisodeStats.Report(new EpisodeResult
            {
                boss = "RL", outcome = outcome, duration = episodeTime,
                bossHP = bossHP, playerHP = pHP, finalPhase = currentPhase,
                bossSwings = m_Swings, bossHits = m_Hits, actionCounts = m_ActionCounts,
            });
            ResetEpisode();
        }
    }

    // ── State machine ──────────────────────────────────────────────────────
    void RunStateMachine()
    {
        Vector3 dirToPlayer = (player.position - transform.position).normalized;
        float distToPlayer = Vector3.Distance(transform.position, player.position);

        if (dirToPlayer != Vector3.zero)
            transform.rotation = Quaternion.LookRotation(dirToPlayer);

        float spd = moveSpeed * phaseSpeedMult;

        switch (currentBossState)
        {
            // ── IDLE: brief pause, query policy ───────────────────────────
            case BossState.Idle:
                if (stateTimer <= 0f)
                {
                    pendingAction = QueryPolicy();
                    lastAction = pendingAction;

                    if (pendingAction == 2)
                        SetBossState(BossState.Dodge);
                    else if (pendingAction == 1 || pendingAction == 3)
                    {
                        if (pendingAction == 3 && !LegacySpecial)
                            bossStamina = Mathf.Max(0f, bossStamina - SpecialCost);
                        SetBossState(BossState.Telegraph);
                    }
                    else
                        SetBossState(BossState.Idle);
                }
                break;

            // ── TELEGRAPH: readable windup, boss slows ─────────────────────
            case BossState.Telegraph:
                rb.MovePosition(transform.position +
                    dirToPlayer * spd * 0.15f * Time.fixedDeltaTime);

                if (stateTimer <= 0f)
                    SetBossState(BossState.Attack);
                break;

            // ── ATTACK: lunge — ONE hit maximum ────────────────────────────
            case BossState.Attack:
                float lunge = pendingAction == 3 ? spd * 2.5f : spd * 1.8f;
                rb.MovePosition(transform.position +
                    dirToPlayer * lunge * Time.fixedDeltaTime);

                if (distToPlayer < attackRange && !hasHitThisAttack)
                {
                    hasHitThisAttack = true;
                    float dmg = pendingAction == 3 ? attackDamage * 2f : attackDamage;

                    // Legacy rule: paid on a hit only, and phase 3 lands it at any stamina.
                    // 3.1 rule: already paid at the wind-up, so a special that connects always lands.
                    if (pendingAction == 3 && (!LegacySpecial || bossStamina >= 20f || currentPhase >= 2))
                    {
                        if (LegacySpecial) bossStamina = Mathf.Max(0f, bossStamina - 20f);
                        playerController?.TakeDamage(dmg);
                        m_Hits++;
                        CombatEvents.RaiseHit(player.position, dmg, true, true);
                        Debug.Log($"[Boss] SPECIAL hit | " +
                                  $"pHP={(playerController?.playerHP ?? 0f):F1}");
                    }
                    else if (pendingAction == 1)
                    {
                        playerController?.TakeDamage(dmg);
                        m_Hits++;
                        CombatEvents.RaiseHit(player.position, dmg, true, false);
                        Debug.Log($"[Boss] Hit | " +
                                  $"pHP={(playerController?.playerHP ?? 0f):F1}");
                    }
                }

                if (stateTimer <= 0f)
                    SetBossState(BossState.Recovery);
                break;

            // ── RECOVERY: slowed + VULNERABLE — player punishes here ───────
            case BossState.Recovery:
                rb.MovePosition(transform.position -
                    dirToPlayer * spd * 0.2f * Time.fixedDeltaTime);

                if (stateTimer <= 0f)
                    SetBossState(BossState.Idle);
                break;

            // ── DODGE: sidestep ────────────────────────────────────────────
            case BossState.Dodge:
                Vector3 perp = new Vector3(-dirToPlayer.z, 0f, dirToPlayer.x);
                rb.MovePosition(transform.position +
                    perp * dodgeSpeed * phaseSpeedMult * Time.fixedDeltaTime);

                if (stateTimer <= 0f)
                    SetBossState(BossState.Idle);
                break;
        }

        // Stamina regen + arena clamp
        bossStamina = Mathf.Min(maxStamina, bossStamina + 4f * Time.fixedDeltaTime);
        Vector3 p = transform.position;
        p.x = Mathf.Clamp(p.x, -9f, 9f);
        p.z = Mathf.Clamp(p.z, -9f, 9f);
        transform.position = p;
    }

    void SetBossState(BossState next)
    {
        currentBossState = next;
        switch (next)
        {
            case BossState.Idle:
                stateTimer = idleDuration;
                break;
            case BossState.Telegraph:
                stateTimer = telegraphDuration;
                m_Swings++;
                TelegraphStarted?.Invoke(pendingAction == 3);
                break;
            case BossState.Attack:
                stateTimer = attackDuration;
                hasHitThisAttack = false;   // ← reset every new swing
                break;
            case BossState.Recovery:
                stateTimer = recoveryDuration;
                break;
            case BossState.Dodge:
                stateTimer = dodgeDuration;
                break;
        }
    }

    // ── Policy query ───────────────────────────────────────────────────────
    int QueryPolicy()
    {
        m_SW.Restart();
        float[] obs = BuildObservations();
        float[] masks = { 1f, 1f, 1f, 1f };
        if (LegacySpecial ? (currentPhase < 2 && bossStamina < 20f) : bossStamina < SpecialCost) masks[3] = 0f;

        if (ExternalPolicy != null)
        {
            int ext = ExternalPolicy(obs, masks);
            for (int i = 0; i < 4; i++) LastMask[i] = masks[i];
            Decisions++;
            if (ext >= 0 && ext < 4) m_ActionCounts[ext]++;
            return ext;
        }

        var obsTensor = new TensorFloat(new TensorShape(1, ObsSize), obs);
        var maskTensor = new TensorFloat(new TensorShape(1, 4), masks);

        m_Worker.SetInput("obs_0", obsTensor);
        m_Worker.SetInput("action_masks", maskTensor);
        m_Worker.Execute();

        var output = m_Worker.PeekOutput("discrete_actions") as TensorInt;
        int action = 1;
        if (output != null) { output.MakeReadable(); action = output[0]; }

        if (PolicyOverride == "attack") action = 1;
        else if (PolicyOverride == "random")
        {
            m_AblationRng ??= new System.Random(PolicySeed ?? 0);
            do { action = m_AblationRng.Next(4); } while (masks[action] < 0.5f);
        }

        if (m_ProbsOutput != null && m_Worker.PeekOutput(m_ProbsOutput) is TensorFloat probs)
        {
            probs.MakeReadable();
            for (int i = 0; i < 4; i++) LastProbs[i] = probs[0, i];
        }
        for (int i = 0; i < 4; i++) LastMask[i] = masks[i];
        Decisions++;

        obsTensor.Dispose();
        maskTensor.Dispose();
        m_SW.Stop();
        LastInferenceMs = m_SW.Elapsed.TotalMilliseconds;
        InferenceMs.Add(LastInferenceMs);
        if (action >= 0 && action < 4) m_ActionCounts[action]++;

        m_Count++;
        if (m_Count % 50 == 0)
        {
            float pHP = playerController != null ? playerController.playerHP : 0f;
            Debug.Log($"[Sentis] action={action} phase={currentPhase} " +
                      $"state={currentBossState} bHP={bossHP:F1} pHP={pHP:F1}");
    
            m_Count = 0;
        }

        return action;
    }

    static int ReadObsSize(Model model)
    {
        foreach (var input in model.inputs)
            if (input.name == "obs_0")
            {
                try { var d = input.shape[input.shape.rank - 1]; if (d.isValue && d.value > 0) return d.value; }
                catch { }
            }
        return BASE_OBS;
    }

    float[] BuildObservations()
    {
        float arena = 10f;
        float maxPHP = playerController != null ? playerController.maxHP : 250f;
        float pHP = playerController != null ? playerController.playerHP : maxPHP;
        float[] obs = new float[ObsSize];

        obs[0] = bossHP / maxHP;
        obs[1] = pHP / maxPHP;
        obs[2] = transform.position.x / arena;
        obs[3] = transform.position.z / arena;
        obs[4] = player.position.x / arena;
        obs[5] = player.position.z / arena;
        obs[6] = Vector3.Distance(transform.position, player.position) / (arena * 2f);
        obs[7] = currentPhase / 2f;
        obs[8] = (float)lastAction / 3f;
        obs[9] = playerRb != null ? playerRb.velocity.x / 10f : 0f;
        obs[10] = playerRb != null ? playerRb.velocity.z / 10f : 0f;
        obs[11] = bossStamina / maxStamina;
        obs[12] = episodeTime / maxEpisodeTime;
        obs[13] = 1f / 3f;
        if (UsesProfile) Profile.Write(obs, BASE_OBS);
        // 20-input models (league with the dash fix): what a player can see of the opponent's dash.
        // Ready = its 0.8 s cooldown is over; invulnerable = inside a dash's 0.2 s of i-frames.
        if (UsesDashInfo)
        {
            obs[BASE_OBS + 4] = playerController != null && playerController.DashReady ? 1f : 0f;
            obs[BASE_OBS + 5] = playerController != null && playerController.Invulnerable ? 1f : 0f;
        }
        return obs;
    }

    // ── Phase ──────────────────────────────────────────────────────────────
    void UpdatePhase()
    {
        previousPhase = currentPhase;
        if (bossHP > maxHP * 0.66f) currentPhase = 0;
        else if (bossHP > maxHP * 0.33f) currentPhase = 1;
        else currentPhase = 2;

        if (currentPhase != previousPhase)
        {
            ApplyPhaseColor(currentPhase);
            Debug.Log($"[Boss] ── PHASE {currentPhase} ── HP={bossHP:F1}");

            if (currentPhase == 1)
            {
                phaseSpeedMult = 1.3f;
                recoveryDuration = 0.65f;
                Debug.Log("[Boss] Phase 1: Speed x1.3, shorter recovery");
            }
            if (currentPhase == 2 && !phase2Triggered)
            {
                phaseSpeedMult = 1.6f;
                recoveryDuration = 0.45f;
                phase2Triggered = true;
                isPulsing = true;
                pulseTimer = 0f;
                Debug.Log("[Boss] Phase 2: ENRAGED — Speed x1.6, recovery x0.45s");
            }
        }
    }

    void ApplyPhaseColor(int phase)
    {
        if (bossMat == null) return;
        Color c = phase == 0 ? Phase0Color : phase == 1 ? Phase1Color : Phase2Color;
        if (bossMat.HasProperty("_BaseColor")) bossMat.SetColor("_BaseColor", c);
        else bossMat.color = c;
    }

    void HandlePulse()
    {
        if (!isPulsing) return;
        pulseTimer += Time.fixedDeltaTime;
        float t = pulseTimer / 0.6f;
        if (t <= 0.5f) transform.localScale = Vector3.Lerp(Vector3.one, Vector3.one * 1.4f, t * 2f);
        else if (t <= 1.0f) transform.localScale = Vector3.Lerp(Vector3.one * 1.4f, Vector3.one, (t - 0.5f) * 2f);
        else { transform.localScale = Vector3.one; isPulsing = false; }
    }

    public void TakeDamage(float damage)
    {
        bossHP -= damage;
        Profile.OnBossHit();
    }

    void OnDestroy() => m_Worker?.Dispose();
}
