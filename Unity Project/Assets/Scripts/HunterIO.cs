using UnityEngine;

/// <summary>
/// Observations, action mask and movement for the RL hunter. Shared by TrainingBridge (training, actions
/// from the Python trainer) and HunterBrain (in-game, actions from HunterAgent.onnx), so the two cannot drift.
/// </summary>
public static class HunterIO
{
    public const int Obs = 19;
    public const int Actions = 14;

    public static void Write(BossAgent boss, PlayerController player, float[] obs, float[] mask)
    {
        Vector3 pp = player.transform.position, bp = boss.transform.position;
        float lim = Mathf.Max(1f, player.arenaLimit);
        obs[0] = Vector3.Distance(new Vector3(pp.x, 0f, pp.z), new Vector3(bp.x, 0f, bp.z)) / 10f;
        obs[1] = pp.x / lim;
        obs[2] = pp.z / lim;
        obs[3] = bp.x / lim;
        obs[4] = bp.z / lim;
        obs[5] = Mathf.Max(player.playerHP, 0f) / player.maxHP;
        obs[6] = Mathf.Max(boss.bossHP, 0f) / boss.maxHP;
        int s = (int)boss.currentBossState;
        for (int i = 0; i < 5; i++) obs[7 + i] = i == s ? 1f : 0f;
        obs[12] = Mathf.Clamp01(boss.StateTimeLeft / 1.5f);
        // The telegraph ring shows which attack is coming, so the hunter may know it too.
        bool winding = boss.currentBossState == BossAgent.BossState.Telegraph || boss.currentBossState == BossAgent.BossState.Attack;
        obs[13] = winding && boss.LastAction == 3 ? 1f : 0f;
        obs[14] = Mathf.Clamp01(boss.Stamina / 100f);
        obs[15] = boss.currentPhase / 2f;
        obs[16] = player.AttackReady ? 1f : 0f;
        obs[17] = player.DashReady ? 1f : 0f;
        obs[18] = boss.EpisodeTime / 90f;

        for (int i = 0; i < Actions; i++) mask[i] = 1f;
        if (!player.AttackReady) mask[9] = mask[10] = 0f;
        if (!player.DashReady) mask[11] = mask[12] = mask[13] = 0f;
    }

    /// <summary>Applies the one-shot part of an action (attack or dash) when it is chosen.</summary>
    public static void Press(PlayerController player, int a)
    {
        if (a == 9 || a == 10) player.agentAttack = true;
        if (a >= 11) player.agentDash = true;
    }

    // Actions are relative to the boss, recomputed every physics step while the action is held:
    // 0 hold, 1 toward, 2 away, 3 strafe left, 4 strafe right, 5 toward-left, 6 toward-right,
    // 7 away-left, 8 away-right, 9 attack while closing in, 10 attack in place,
    // 11 dash left, 12 dash right, 13 dash away.
    public static Vector3 Move(BossAgent boss, PlayerController player, int a)
    {
        Vector3 to = boss.transform.position - player.transform.position; to.y = 0f;
        to = to.sqrMagnitude > 1e-6f ? to.normalized : Vector3.forward;
        Vector3 left = new Vector3(-to.z, 0f, to.x);
        Vector3 m;
        switch (a)
        {
            case 1: case 9: m = to; break;
            case 2: case 13: m = -to; break;
            case 3: case 11: m = left; break;
            case 4: case 12: m = -left; break;
            case 5: m = to + left; break;
            case 6: m = to - left; break;
            case 7: m = -to + left; break;
            case 8: m = -to - left; break;
            default: m = Vector3.zero; break;
        }
        return m.sqrMagnitude > 1e-6f ? m.normalized : Vector3.zero;
    }
}
