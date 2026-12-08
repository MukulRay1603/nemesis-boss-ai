using UnityEngine;

/// <summary>
/// Cinematic time for the menus. The fight never stops being real; only its speed changes.
///   Home screen    the AI boss fights the AI hunter behind the menu in slow motion (0.3x)
///   Paused, Watch  the same fight slows to 0.15x
///   Paused, Fight  the fight ramps down to a standstill (a pause must not cost the player health)
///   Playing        1x
/// Going down eases out over about 0.6 s (a bullet-time ramp); coming back takes about 0.25 s, so
/// the player gets control back promptly.
/// <see cref="Cinematic"/> (0..1) follows the same ramp and drives the held menu camera shot
/// (ArenaCamera), the graded look (VisualFX) and softer, lower sound (AudioFX).
///
/// While time runs slower than 1x the two fighters' rigidbodies interpolate, so slow motion is
/// smooth instead of stepping at the fixed-update rate. That only changes how the bodies are drawn
/// between physics steps; at 1x interpolation is off again, as before.
/// Defers to the study survey (which pauses time itself) and to hit-stop (only runs at 1x).
/// Not created in eval, training or recording runs, so it never touches measured fights.
/// </summary>
public class TimeDirector : MonoBehaviour
{
    public static float Cinematic { get; private set; }
    public static bool Active => instance != null;

    static TimeDirector instance;
    float scale = 1f;
    Rigidbody[] bodies;
    bool interpolating;

    const float HomeScale = 0.3f, WatchPauseScale = 0.15f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        foreach (var f in new[] { "-nemesisEval", "-nemesisTrain", "-nemesisRecord" })
            if (System.Array.IndexOf(args, f) >= 0) return;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        var b = FindObjectOfType<BossAgent>();
        if (b == null || b.player == null) return;
        instance = new GameObject("TimeDirector").AddComponent<TimeDirector>();
        instance.bodies = new[] { b.GetComponent<Rigidbody>(), b.player.GetComponent<Rigidbody>() };
    }

    /// True while the pause screen is open in a fight. Time eases to a stop instead of cutting, so a
    /// swing already under way could still land during the ramp; the player takes no damage meanwhile.
    /// Always false in eval and training runs (no TimeDirector there).
    public static bool PauseShield => instance != null && GameFlow.HumanMode && SettingsMenu.IsOpen && !GameFlow.StartScreenOpen;

    void OnDestroy() { if (instance == this) instance = null; }

    void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        bool home = GameFlow.StartScreenOpen;
        bool paused = SettingsMenu.IsOpen && !home;
        float target = home ? HomeScale : paused ? (GameFlow.HumanMode ? 0f : WatchPauseScale) : 1f;
        float cineTarget = home || paused ? 1f : 0f;

        // Ease toward the target: slow, graceful on the way down; quick on the way back.
        float rate = target < scale ? 5f : 13f;           // about 0.6 s down, 0.25 s back
        scale = Mathf.Lerp(scale, target, 1f - Mathf.Exp(-rate * dt));
        if (Mathf.Abs(scale - target) < 0.004f) scale = target;
        Cinematic = Mathf.Lerp(Cinematic, cineTarget, 1f - Mathf.Exp(-(cineTarget > Cinematic ? 4f : 11f) * dt));

        if (Study.SurveyOpen) return;                          // the survey owns time while it is open
        bool slow = scale < 0.999f;
        if (slow || Time.timeScale < 0.999f && Time.timeScale != 0.05f)
            Time.timeScale = scale;                            // 0.05 is a hit-stop at 1x: leave it alone
        SetInterpolation(slow);
    }

    void SetInterpolation(bool on)
    {
        if (on == interpolating) return;
        interpolating = on;
        foreach (var rb in bodies)
            if (rb != null) rb.interpolation = on ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
    }
}
