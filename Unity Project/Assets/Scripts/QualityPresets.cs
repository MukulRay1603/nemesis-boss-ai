using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Four graphics presets plus "Auto", which picks one from the machine's specs.
///
///   Low     URP-Performant, 0.75 render scale, no shadows, no post-processing, minimal effects, 60 fps cap
///   Medium  URP-Balanced, full res, shadows, tonemapping/vignette, no bloom, reduced effects
///   High    URP-HighFidelity, 4x MSAA, soft shadows, full post-processing (bloom etc.), all effects
///   Ultra   High + 1.5x supersampling, longer shadow distance, extra lights
///
/// Auto starts from a guess based on the device (below), then adjusts itself from the frame rate it
/// actually measures (AutoTuner): it steps down when the game runs under 40 fps and steps up once
/// when it holds about 58 fps or more with room to spare. After a step down it never steps up
/// again in that session, so it cannot flip back and forth. Picking a preset by hand turns this off.
/// Choose in the in-game settings menu (Esc), or with -quality low|medium|high|ultra|auto.
/// The choice is saved in PlayerPrefs. URP assets are cloned at runtime so the project files never change.
/// </summary>
public static class QualityPresets
{
    public enum Preset { Low = 0, Medium = 1, High = 2, Ultra = 3 }

    const string PrefKey = "nemesis.quality";   // -1 = auto

    public static Preset Current { get; private set; } = Preset.High;
    public static bool IsAuto { get; private set; } = true;
    public static event Action Changed;

    /// 0 = minimal, 1 = reduced, 2 = full, 3 = full + extras. Read by VisualFX.
    public static int FxTier => (int)Current;
    public static bool PostProcessing => Current >= Preset.Medium;
    public static bool Bloom => Current >= Preset.High;

    static UniversalRenderPipelineAsset[] clones;

    /// Picks a preset from VRAM, CPU cores and shader model. Thresholds are deliberately conservative.
    public static Preset Detect(out string reason)
    {
        int vram = SystemInfo.graphicsMemorySize;        // MB
        int cores = SystemInfo.processorCount;
        int shader = SystemInfo.graphicsShaderLevel;
        bool handheld = SystemInfo.deviceType == DeviceType.Handheld;
        bool integrated = SystemInfo.graphicsDeviceName.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          SystemInfo.graphicsDeviceName.IndexOf("UHD", StringComparison.OrdinalIgnoreCase) >= 0;

        Preset p;
        if (handheld || shader < 45 || vram < 2048) p = Preset.Low;
        else if (integrated || vram < 4096 || cores < 4) p = Preset.Medium;
        else if (vram < 8192 || cores < 8) p = Preset.High;
        else p = Preset.Ultra;

        // Browsers don't report VRAM reliably (it often reads as ~0), so the thresholds above are
        // meaningless there: default to Medium on desktop browsers and Low on phones and tablets.
        if (Application.platform == RuntimePlatform.WebGLPlayer)
        {
            p = Application.isMobilePlatform || handheld ? Preset.Low : Preset.Medium;
            reason = Application.isMobilePlatform || handheld ? "a phone or tablet browser" : "a desktop browser";
            return p;
        }
        reason = $"{ShortGpuName(SystemInfo.graphicsDeviceName)}, {vram / 1024f:0.#} GB VRAM, {cores} threads";
        return p;
    }

    /// "NVIDIA GeForce RTX 3080 (0x2216) Direct3D11 ..." -> "NVIDIA GeForce RTX 3080": fits on one line.
    static string ShortGpuName(string n)
    {
        if (string.IsNullOrEmpty(n)) return "this GPU";
        int cut = n.IndexOfAny(new[] { '(', '/', ',' });
        if (cut > 0) n = n.Substring(0, cut);
        n = n.Replace("ANGLE", "").Trim();
        return n.Length > 32 ? n.Substring(0, 32).TrimEnd() : n;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;   // headless eval
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nemesisEval") >= 0) return;

        string arg = null;
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-quality");
        if (i >= 0 && i + 1 < args.Length) arg = args[i + 1].ToLowerInvariant();

        if (arg != null && arg != "auto" && Enum.TryParse(arg, true, out Preset fromArg)) Apply(fromArg, false);
        else if (arg == "auto") ApplyAuto();
        else
        {
            int saved = PlayerPrefs.GetInt(PrefKey, -1);
            if (saved >= 0 && saved <= 3) Apply((Preset)saved, false);
            else ApplyAuto();
        }
    }

    public static void ApplyAuto()
    {
        Apply(Detect(out _), true);
        AutoNote = "";
        if (tuner == null && Application.isPlaying)
            tuner = new GameObject("QualityAutoTuner").AddComponent<AutoTuner>();
        tuner.Restart();
    }

    /// Last automatic change, for the settings menu ("" until the tuner has changed anything).
    public static string AutoNote { get; private set; } = "";
    static AutoTuner tuner;

    /// Measures real frame times (unscaled, so slow motion does not count) in 3 s windows after a
    /// 4 s warm-up, and moves the Auto preset one step at a time.
    class AutoTuner : MonoBehaviour
    {
        float warm, windowT;
        readonly System.Collections.Generic.List<float> frames = new System.Collections.Generic.List<float>();
        int goodWindows;
        bool steppedDown;

        void Awake() => DontDestroyOnLoad(gameObject);
        public void Restart() { warm = 0f; windowT = 0f; frames.Clear(); goodWindows = 0; steppedDown = false; }

        void Update()
        {
            if (!IsAuto) return;
            float dt = Time.unscaledDeltaTime;
            warm += dt;
            if (warm < 4f || dt <= 0f || dt > 0.5f) return;   // skip warm-up and hitches (tab switches)
            frames.Add(dt);
            windowT += dt;
            if (windowT < 3f) return;

            frames.Sort();
            float median = frames[frames.Count / 2], p90 = frames[(int)(frames.Count * 0.9f)];
            float fps = 1f / median;
            frames.Clear();
            windowT = 0f;

            Preset max = Application.platform == RuntimePlatform.WebGLPlayer ? Preset.High : Preset.Ultra;
            if (fps < 40f && Current > Preset.Low)
            {
                Step(Current - 1, fps, "down");
                steppedDown = true;
                goodWindows = 0;
            }
            else if (!steppedDown && fps >= 57f && p90 < 1f / 45f && Current < max)
            {
                if (++goodWindows >= 2) { Step(Current + 1, fps, "up"); goodWindows = 0; }
            }
            else goodWindows = 0;
        }

        void Step(Preset to, float fps, string dir)
        {
            Apply(to, true);
            AutoNote = $"Auto stepped {dir} to {to} after measuring {fps:0} fps.";
            warm = 2f;   // short settle time before the next window
            Debug.Log("[Quality] " + AutoNote);
        }
    }

    public static void Apply(Preset p, bool auto)
    {
        Current = p;
        IsAuto = auto;
        PlayerPrefs.SetInt(PrefKey, auto ? -1 : (int)p);

        // Quality levels in ProjectSettings: 0 Performant, 1 Balanced, 2 High Fidelity
        int level = Mathf.Min((int)p, 2);
        QualitySettings.SetQualityLevel(level, true);

        clones ??= new UniversalRenderPipelineAsset[4];
        if (clones[(int)p] == null && QualitySettings.renderPipeline is UniversalRenderPipelineAsset src)
        {
            var c = UnityEngine.Object.Instantiate(src);
            c.name = src.name + " (" + p + ")";
            switch (p)
            {
                case Preset.Low:
                    c.renderScale = 0.75f; c.msaaSampleCount = 1; c.shadowDistance = 0f; break;
                case Preset.Medium:
                    c.renderScale = 1f; c.msaaSampleCount = 2; c.shadowDistance = 35f; break;
                case Preset.High:
                    c.renderScale = 1f; c.msaaSampleCount = 4; c.shadowDistance = 50f; break;
                case Preset.Ultra:
                    c.renderScale = 1.5f; c.msaaSampleCount = 4; c.shadowDistance = 80f; break;
            }
            clones[(int)p] = c;
        }
        if (clones[(int)p] != null) QualitySettings.renderPipeline = clones[(int)p];

        QualitySettings.vSyncCount = p == Preset.Low ? 0 : 1;
        // On the web a frame cap makes Unity time frames with setTimeout instead of the browser's frame
        // callback, which judders; the browser already paces to the display there.
        Application.targetFrameRate = p == Preset.Low && Application.platform != RuntimePlatform.WebGLPlayer ? 60 : -1;

        foreach (var cam in Camera.allCameras)
        {
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = PostProcessing;
            data.antialiasing = p >= Preset.High ? AntialiasingMode.SubpixelMorphologicalAntiAliasing
                                                 : AntialiasingMode.None;
        }
        Changed?.Invoke();
    }
}
