using UnityEngine;

/// <summary>
/// Runtime camera rig with two modes (C cycles, or -camera third|broadcast):
///   ThirdPerson  over-the-shoulder lock-on behind the player, always framing the boss
///   Broadcast    elevated three-quarter view of the whole arena
/// Adds camera shake on hits (driven by CombatEvents, Perlin noise so it never touches
/// UnityEngine.Random, which the scripted player and FSM boss use).
/// The scene's original camera sat at player height behind the player, so the player capsule
/// hid the boss. Pass -fixedCamera to keep that original camera.
/// </summary>
public class ArenaCamera : MonoBehaviour
{
    public enum Mode { ThirdPerson, Broadcast }
    public static Mode CurrentMode = Mode.ThirdPerson;
    public static event System.Action ModeChanged;

    public Transform boss, player;

    [Header("Third person")]
    public float distance = 7.4f;
    public float height = 3.5f;
    public float shoulder = 2.3f;
    public float lookBias = 0.65f;          // 0 = look at player, 1 = look at boss
    public float positionSmooth = 0.16f;

    [Header("Broadcast")]
    public Vector3 broadcastOffset = new Vector3(0f, 12.5f, -12.5f);
    public float broadcastFollow = 0.35f;

    Camera cam;
    Vector3 vel, lookPoint, lastFwd = Vector3.forward;
    float trauma, shakeT;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var args = System.Environment.GetCommandLineArgs();
        if (System.Array.IndexOf(args, "-fixedCamera") >= 0) return;
        if (System.Array.IndexOf(args, "-nemesisEval") >= 0) return;
        int i = System.Array.IndexOf(args, "-camera");
        if (i >= 0 && i + 1 < args.Length)
            CurrentMode = args[i + 1].ToLowerInvariant().StartsWith("broad") ? Mode.Broadcast : Mode.ThirdPerson;

        var cam = Camera.main;
        var boss = GameObject.Find("Boss");
        var player = GameObject.Find("Player");
        if (cam == null || boss == null || player == null) return;
        var rig = cam.gameObject.AddComponent<ArenaCamera>();
        rig.boss = boss.transform;
        rig.player = player.transform;
    }

    public static void SetMode(Mode m)
    {
        CurrentMode = m;
        ModeChanged?.Invoke();
    }

    void Start()
    {
        cam = GetComponent<Camera>();
        CombatEvents.Hit += OnHit;
        Snap();
    }

    void OnDestroy() => CombatEvents.Hit -= OnHit;

    void OnHit(Vector3 pos, float dmg, bool byBoss, bool special)
    {
        // Bigger kick when the boss lands a blow; the camera is "with" the player.
        trauma = Mathf.Min(1f, trauma + (byBoss ? (special ? 0.75f : 0.5f) : 0.18f));
    }

    void Snap()
    {
        Vector3 tb = boss.position - player.position; tb.y = 0f;
        if (tb.sqrMagnitude > 0.04f) lastFwd = tb.normalized;   // face the boss at once, no damped turn
        Desired(out var pos, out var look);
        transform.position = pos;
        lookPoint = look;
        transform.rotation = Quaternion.LookRotation(look - pos);
    }

    void Desired(out Vector3 pos, out Vector3 look)
    {
        if (CurrentMode == Mode.Broadcast)
        {
            Vector3 mid = (boss.position + player.position) * 0.5f;
            mid.y = 0f;
            Vector3 focus = Vector3.Lerp(Vector3.zero, mid, broadcastFollow);
            pos = focus + broadcastOffset;
            look = focus + Vector3.up * 0.5f;
            return;
        }

        Vector3 toBoss = boss.position - player.position;
        toBoss.y = 0f;
        // Turn toward the boss with damping, slower when the boss is close (there its bearing swings
        // fast as it passes the player, which made the view whip around).
        if (toBoss.sqrMagnitude > 0.04f)
        {
            float near = Mathf.Clamp01((toBoss.magnitude - 1.2f) / 3f);
            float rate = Mathf.Lerp(1.2f, 4.5f, near);
            lastFwd = Vector3.Slerp(lastFwd, toBoss.normalized, 1f - Mathf.Exp(-rate * Mathf.Min(Time.unscaledDeltaTime, 0.1f)));
            lastFwd.y = 0f;
            if (lastFwd.sqrMagnitude < 1e-4f) lastFwd = toBoss.normalized;
            lastFwd.Normalize();
        }
        Vector3 fwd = lastFwd;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 pivot = player.position + Vector3.up * 0.9f;

        // Pull back a little when the boss is far so both stay on screen. When you are playing,
        // sit higher and further back so your own character stays fully in frame.
        bool human = GameFlow.HumanMode;
        float dist = (human ? distance + 1.2f : distance) + Mathf.Clamp(toBoss.magnitude - 4f, 0f, 8f) * 0.25f;
        pos = pivot - fwd * dist + Vector3.up * (human ? height + 1.0f : height) + right * shoulder;

        // Stay inside the arena walls (inner face at +-9.5) so they never block the view.
        pos.x = Mathf.Clamp(pos.x, -9.2f, 9.2f);
        pos.z = Mathf.Clamp(pos.z, -9.2f, 9.2f);
        look = Vector3.Lerp(pivot, boss.position + Vector3.up * 0.6f, human ? lookBias - 0.1f : lookBias);
    }

    GameObject playerLabel;
    Vector3 cineMid, shotDir;
    bool cineInit, shotSet;
    float shotAge;

    /// Menu and pause shot: a held two-shot from the side of the fighters, not an orbit (the old
    /// constant circle made people dizzy). The camera sits off the line between the fighters so they
    /// never overlap, on whichever side has more room before the walls, with a very slow push in.
    /// It only picks a new angle (a cut, not a swing) when the fighters have turned so far that they
    /// would line up one behind the other, and never sooner than 5 s after the last cut.
    /// On the home screen the subjects sit right of centre to leave the left side for the menu.
    void Cinematic(out Vector3 pos, out Vector3 look, out bool cut)
    {
        Vector3 mid = (boss.position + player.position) * 0.5f;
        mid.y = 0f;
        Vector3 axis = boss.position - player.position; axis.y = 0f;
        float sep = axis.magnitude;
        axis = sep > 0.05f ? axis / sep : Vector3.right;
        if (!cineInit) { cineMid = mid; cineInit = true; }
        cineMid = Vector3.Lerp(cineMid, mid, 1f - Mathf.Exp(-1.5f * Mathf.Min(Time.unscaledDeltaTime, 0.1f)));

        cut = false;
        shotAge += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (!shotSet || (Mathf.Abs(Vector3.Dot(shotDir, axis)) > 0.82f && shotAge > 5f))
        {
            shotDir = PickShot(cineMid, axis);
            shotSet = true; shotAge = 0f; cut = true;
        }

        float want = Mathf.Max(6.4f, sep * 0.9f + 4.2f) * (1f - 0.06f * Mathf.Clamp01(shotAge / 14f));
        float room = Room(cineMid, shotDir);
        float r = Mathf.Min(want, room);
        float h = 2.0f + Mathf.Max(0f, want - r) * 0.7f;   // short of room: rise and look down, never move into the fighters
        pos = cineMid + shotDir * r + Vector3.up * h;
        look = cineMid + Vector3.up * 1.0f;
        if (GameFlow.StartScreenOpen)
        {
            Vector3 right = Vector3.Cross(Vector3.up, -shotDir);
            look -= right * 1.6f;          // aim left of the subjects: they appear right of centre
        }
    }

    /// Side-on direction (from the fighters toward the camera), turned 25 degrees toward the player's
    /// end for some depth, on the side with more room.
    Vector3 PickShot(Vector3 mid, Vector3 axis)
    {
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        Vector3 a = (side * 0.906f - axis * 0.423f).normalized;
        Vector3 b = (-side * 0.906f - axis * 0.423f).normalized;
        return Room(mid, a) >= Room(mid, b) ? a : b;
    }

    /// Distance from mid along dir before the camera would leave the arena (inner wall face 9.5).
    static float Room(Vector3 mid, Vector3 dir)
    {
        const float lim = 9.0f;
        float t = 30f;
        if (dir.x > 1e-4f) t = Mathf.Min(t, (lim - mid.x) / dir.x);
        if (dir.x < -1e-4f) t = Mathf.Min(t, (-lim - mid.x) / dir.x);
        if (dir.z > 1e-4f) t = Mathf.Min(t, (lim - mid.z) / dir.z);
        if (dir.z < -1e-4f) t = Mathf.Min(t, (-lim - mid.z) / dir.z);
        return Mathf.Max(2.5f, t);
    }

    Vector3 lastBossPos, lastPlayerPos;
    bool posInit;
    Vector3 cinePos; Quaternion cineRot; bool cinePoseInit;

    bool overlayLooked, hasOverlay;

    void LateUpdate()
    {
        if (boss == null || player == null) return;
        // The floating "HUNTER" label sits right in the line of sight from behind the player.
        if (playerLabel == null)
            foreach (Transform c in player) if (c.name.StartsWith("Label_")) playerLabel = c.gameObject;
        if (!overlayLooked) { hasOverlay = FindObjectOfType<BossDebugOverlay>() != null; overlayLooked = true; }   // once, not every frame
        if (playerLabel != null && !hasOverlay)
            playerLabel.SetActive(CurrentMode == Mode.Broadcast);
        // A new fight teleports both fighters: cut to the new view instead of swinging across the arena.
        bool teleported = posInit && ((boss.position - lastBossPos).sqrMagnitude > 9f || (player.position - lastPlayerPos).sqrMagnitude > 9f);
        lastBossPos = boss.position; lastPlayerPos = player.position; posInit = true;
        if (teleported)
        {
            Snap(); vel = Vector3.zero;
            cineInit = false; shotSet = false;   // the menu shot also starts over around the new positions
        }
        Desired(out var target, out var look);

        float dt = Time.deltaTime;
        transform.position = Vector3.SmoothDamp(transform.position, target, ref vel, positionSmooth, Mathf.Infinity, dt);
        lookPoint = Vector3.Lerp(lookPoint, look, 1f - Mathf.Exp(-10f * dt));
        transform.rotation = Quaternion.LookRotation(lookPoint - transform.position);
        // Narrower-than-16:9 screens get a wider field of view so the sides of the arena stay visible.
        float widen = Mathf.Clamp((1.78f - cam.aspect) * 18f, 0f, 14f);
        float fov = (CurrentMode == Mode.Broadcast ? 50f : 58f) + widen;

        // Menus: blend into a held cinematic shot (real time, so it still settles while the fight
        // itself is slowed or stopped), with a longer lens.
        float w = TimeDirector.Cinematic;
        if (w > 0.001f)
        {
            Cinematic(out var cpos, out var clook, out bool cut);
            // Ease the held shot (real time) so the push-in and small reframes stay smooth; a new
            // angle is a cut. Entering the menu blends from the gameplay view (smoothstep below).
            var crot = Quaternion.LookRotation(clook - cpos);
            if (!cinePoseInit || cut || teleported) { cinePos = cpos; cineRot = crot; cinePoseInit = true; }
            float e = 1f - Mathf.Exp(-2.5f * Mathf.Min(Time.unscaledDeltaTime, 0.1f));
            cinePos = Vector3.Lerp(cinePos, cpos, e);
            cineRot = Quaternion.Slerp(cineRot, crot, e);
            float k = w * w * (3f - 2f * w);   // smoothstep
            var rot = Quaternion.Slerp(transform.rotation, cineRot, k);
            transform.position = Vector3.Lerp(transform.position, cinePos, k);
            transform.rotation = rot;
            fov = Mathf.Lerp(fov, 40f + widen, k);
        }
        else { shotSet = false; cinePoseInit = false; }   // next menu or pause starts with a fresh shot
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, fov, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));

        // Trauma-based shake: offset and roll from Perlin noise, scaled by trauma squared.
        shakeT += dt * 22f;
        float s = trauma * trauma;
        if (s > 0.0001f)
        {
            transform.position += transform.right * (Mathf.PerlinNoise(shakeT, 0.1f) - 0.5f) * 0.5f * s
                                + transform.up * (Mathf.PerlinNoise(0.3f, shakeT) - 0.5f) * 0.5f * s;
            transform.rotation *= Quaternion.Euler(0f, 0f, (Mathf.PerlinNoise(shakeT, 0.7f) - 0.5f) * 6f * s);
        }
        trauma = Mathf.Max(0f, trauma - dt * 1.6f);

        if (Input.GetKeyDown(KeyCode.C))
            SetMode(CurrentMode == Mode.ThirdPerson ? Mode.Broadcast : Mode.ThirdPerson);
    }
}
