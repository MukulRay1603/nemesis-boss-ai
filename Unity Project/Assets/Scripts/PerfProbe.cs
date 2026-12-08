using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Profiling;

/// Performance and load probe, only with -perfLog PATH (desktop builds). Runs a fixed script and quits:
/// the home screen (slowed, cinematic) at Low and Ultra, Watch mode at each preset, the Watch pause,
/// then a longer Ultra soak to look for memory growth. Frame rate is uncapped (vsync off) so the
/// numbers show headroom, not the cap. Writes PATH (one row per phase) and PATH_mem.csv (every 5 s).
public class PerfProbe : MonoBehaviour
{
    string path;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, "-perfLog");
        if (i < 0 || i + 1 >= args.Length) return;
        var go = new GameObject("PerfProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<PerfProbe>().path = args[i + 1];
    }

    struct Phase { public string name; public QualityPresets.Preset preset; public float secs; public int mode; }  // mode 0 home, 1 watch, 2 watch paused

    IEnumerator Start()
    {
        var phases = new[]
        {
            new Phase { name = "home",  preset = QualityPresets.Preset.Low,    secs = 15, mode = 0 },
            new Phase { name = "home",  preset = QualityPresets.Preset.Ultra,  secs = 15, mode = 0 },
            new Phase { name = "watch", preset = QualityPresets.Preset.Low,    secs = 30, mode = 1 },
            new Phase { name = "watch", preset = QualityPresets.Preset.Medium, secs = 30, mode = 1 },
            new Phase { name = "watch", preset = QualityPresets.Preset.High,   secs = 30, mode = 1 },
            new Phase { name = "watch", preset = QualityPresets.Preset.Ultra,  secs = 30, mode = 1 },
            new Phase { name = "pause", preset = QualityPresets.Preset.Ultra,  secs = 10, mode = 2 },
            new Phase { name = "soak",  preset = QualityPresets.Preset.Ultra,  secs = 90, mode = 1 },
        };
        var sb = new StringBuilder("phase,preset,secs,frames,fps_mean,p50_ms,p95_ms,p99_ms,max_ms,gc0_collections,mono_used_mb_start,mono_used_mb_end,unity_alloc_mb_start,unity_alloc_mb_end,screen\n");
        var mem = new StringBuilder("t_s,phase,preset,mono_used_mb,mono_heap_mb,unity_alloc_mb,unity_reserved_mb,gc0_collections\n");
        yield return new WaitForSecondsRealtime(4f);                    // load and warm-up
        float t0 = Time.realtimeSinceStartup, nextMem = 0f;
        var times = new List<float>(20000);
        foreach (var ph in phases)
        {
            QualityPresets.Apply(ph.preset, false);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 1000;
            if (ph.mode >= 1 && GameFlow.StartScreenOpen) GameFlow.StartFromHome(false);
            if (ph.mode == 2) SettingsMenu.Open();
            yield return new WaitForSecondsRealtime(2f);               // let the switch settle (shaders, ramps)
            times.Clear();
            int gc0 = System.GC.CollectionCount(0);
            float mono0 = Profiler.GetMonoUsedSizeLong() / 1048576f, alloc0 = Profiler.GetTotalAllocatedMemoryLong() / 1048576f;
            float end = Time.realtimeSinceStartup + ph.secs;
            while (Time.realtimeSinceStartup < end)
            {
                yield return null;
                times.Add(Time.unscaledDeltaTime * 1000f);
                float t = Time.realtimeSinceStartup - t0;
                if (t >= nextMem)
                {
                    nextMem = t + 5f;
                    mem.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:F0},{1},{2},{3:F1},{4:F1},{5:F1},{6:F1},{7}\n", t, ph.name, ph.preset,
                        Profiler.GetMonoUsedSizeLong() / 1048576f, Profiler.GetMonoHeapSizeLong() / 1048576f,
                        Profiler.GetTotalAllocatedMemoryLong() / 1048576f, Profiler.GetTotalReservedMemoryLong() / 1048576f, System.GC.CollectionCount(0));
                }
            }
            if (ph.mode == 2) SettingsMenu.Close();
            var s = times.ToArray(); System.Array.Sort(s);
            float sum = 0f; foreach (var v in s) sum += v;
            float P(float q) => s.Length == 0 ? 0f : s[Mathf.Clamp(Mathf.RoundToInt(q * (s.Length - 1)), 0, s.Length - 1)];
            sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F1},{5:F2},{6:F2},{7:F2},{8:F2},{9},{10:F1},{11:F1},{12:F1},{13:F1},{14}x{15}\n",
                ph.name, ph.preset, ph.secs, s.Length, s.Length / Mathf.Max(0.001f, sum / 1000f), P(0.5f), P(0.95f), P(0.99f), s.Length > 0 ? s[s.Length - 1] : 0f,
                System.GC.CollectionCount(0) - gc0, mono0, Profiler.GetMonoUsedSizeLong() / 1048576f, alloc0, Profiler.GetTotalAllocatedMemoryLong() / 1048576f, Screen.width, Screen.height);
        }
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, sb.ToString());
        File.WriteAllText(Path.ChangeExtension(path, null) + "_mem.csv", mem.ToString());
        Application.Quit();
    }
}
