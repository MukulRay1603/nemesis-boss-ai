using Unity.Sentis;
using UnityEngine;

/// <summary>
/// Runs the co-trained RL hunter (HunterAgent.onnx from train_league.py) inside the game, in place of the
/// scripted bot. Same observations, mask, moveset and decision rate (every 10 physics steps) as training,
/// through HunterIO, so what you watch is what was trained.
///
///     -hunterBrain HunterAgent        name of a ModelAsset under Assets/Resources
///     -bossModel   BossAgent_league   optional: swap the boss's ONNX for one under Assets/Resources
///     -watchBot                       in a normal window, keep the scripted bot for Watch mode
///
/// In a normal window (no eval, train or record flag) Watch mode uses the shipped hunter, Resources/HunterAgent,
/// by default. Fight mode hands the player back to the human: the brain idles while humanControlled is set.
///
/// Works with every EvalRunner mode (-nemesisEval / -nemesisRecord) and in a normal window.
/// Action sampling is seeded from BossAgent.PolicySeed when the eval runner sets it.
/// </summary>
[DefaultExecutionOrder(-50)]   // actions are set before PlayerController.FixedUpdate runs
public class HunterBrain : MonoBehaviour
{
    public const int DecideEvery = 10;

    public static string ModelName { get; private set; }
    /// <summary>True when an RL hunter is loaded (it plays whenever the human is not in control).</summary>
    public static bool Active { get; private set; }
    public static int Decisions { get; private set; }
    public static readonly int[] ActionCounts = new int[HunterIO.Actions];

    BossAgent boss;
    PlayerController player;
    IWorker worker;
    readonly float[] obs = new float[HunterIO.Obs];
    readonly float[] mask = new float[HunterIO.Actions];
    int step, action;
    HunterIO.Lag lag;
    public static string LagSpec { get; private set; }
    float lastEpisodeTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        string Arg(string n) { int i = System.Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (Arg("-nemesisTrain") != null) return;   // training: the trainer drives the hunter

        var b = Object.FindObjectOfType<BossAgent>();
        if (b == null) return;

        string bossModel = Arg("-bossModel");
        if (bossModel != null)
        {
            var asset = Resources.Load<ModelAsset>(bossModel);
            if (asset != null) { b.modelAsset = asset; Debug.LogWarning($"[Hunter] boss model: {bossModel}"); }
            else Debug.LogError($"[Hunter] boss model '{bossModel}' not found in Resources");
        }

        string name = Arg("-hunterBrain");
        if (name == null)
        {
            // Normal window: the RL hunter plays Watch mode, unless -watchBot asks for the scripted bot.
            bool tool = false;
            foreach (var f in new[] { "-nemesisEval", "-nemesisRecord", "-nemesisFrames" })
                if (System.Array.IndexOf(args, f) >= 0) tool = true;
            if (tool || System.Array.IndexOf(args, "-watchBot") >= 0) return;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            name = "HunterAgent";
        }
        var model = Resources.Load<ModelAsset>(name);
        if (model == null) { Debug.LogError($"[Hunter] model '{name}' not found in Resources"); return; }
        var hb = new GameObject("HunterBrain").AddComponent<HunterBrain>();
        hb.Init(b, model, name);
    }

    ModelAsset asset;

    void Init(BossAgent b, ModelAsset a, string name)
    {
        boss = b;
        player = b.player.GetComponent<PlayerController>();
        asset = a;
        ModelName = name;
        Active = true;
        player.humanControlled = false;
        player.agentControlled = true;
    }

    // Start, not Init: every bootstrap (EvalRunner sets PolicySeed) has run by now.
    void Start()
    {
        var m = ModelLoader.Load(asset);
        if (BossAgent.PolicySeed.HasValue)
            foreach (var layer in m.layers)
                if (layer is Unity.Sentis.Layers.RandomLayer rnd)
                {
                    rnd.hasSeed = true;
                    rnd.seed = BossAgent.PolicySeed.Value + 7919;   // differs from the boss's stream
                    rnd.ResetSeed();
                }
        worker = WorkerFactory.CreateWorker(BackendType.CPU, m);   // 19 inputs: CPU is plenty
        lag = new HunterIO.Lag((BossAgent.PolicySeed ?? 0) + 17, HunterIO.Lag.Arg());
        LagSpec = $"{lag.Min}-{lag.Max}";
        Debug.LogWarning($"[Hunter] RL hunter '{ModelName}' controls the player, reaction lag {LagSpec} steps");
    }

    void FixedUpdate()
    {
        if (worker == null) return;
        // PlayerController.ResetEpisode clears agentControlled-adjacent state; keep control and restart the
        // decision clock when a new fight begins (episode time goes back to zero).
        if (boss.EpisodeTime < lastEpisodeTime) { step = 0; action = 0; lag.Reset(); }
        lastEpisodeTime = boss.EpisodeTime;
        if (player.humanControlled)
        {
            // Fight mode: the human plays. Start clean when Watch mode comes back.
            player.agentControlled = false;
            step = 0; action = 0; lag.Reset();
            return;
        }
        player.agentControlled = true;

        HunterIO.Write(boss, player, obs, mask);
        lag.Record(obs);
        if (step % DecideEvery == 0)
        {
            lag.Apply(obs);
            using var o = new TensorFloat(new TensorShape(1, HunterIO.Obs), obs);
            using var k = new TensorFloat(new TensorShape(1, HunterIO.Actions), mask);
            worker.SetInput("obs_0", o);
            worker.SetInput("action_masks", k);
            worker.Execute();
            if (worker.PeekOutput("discrete_actions") is TensorInt t)
            {
                t.MakeReadable();
                action = Mathf.Clamp(t[0], 0, HunterIO.Actions - 1);
            }
            HunterIO.Press(player, action);
            Decisions++;
            ActionCounts[action]++;
        }
        step++;
        player.agentMove = HunterIO.Move(boss, player, action);
    }

    void OnDestroy() { worker?.Dispose(); Active = false; }
}
