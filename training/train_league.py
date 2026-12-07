"""
Nemesis: co-training the boss and the hunter in the real Unity game (self-play league).

Both sides are PPO agents. The hunter uses the human player's moveset and decides every 0.2 s;
the boss decides at each state-machine Idle, as in the shipped game. Each fight, per game instance,
the trainer picks who plays (a small league):

    current boss  vs current hunter     both learn                         (most fights)
    current boss  vs past hunter        boss learns, cannot forget old counters
    past boss     vs current hunter     hunter learns against older bosses
    current boss  vs scripted bot       keeps the boss honest against the shipped opponent

Snapshots of both policies join the pool every --snapshot-every updates. Nothing about the game's
rules changes: if the special attack stays dominant against a hunter that learns, that is evidence
it is a balance problem, not a training artefact.

Protocol: see TrainingBridge.cs (flag -hunter 1).

Usage (from the repo root, training venv):
    python training/train_league.py --envs 12 --max-hours 3 --run-id league_v6 --boss-init results/ppo_v5/agent.pt
    python training/train_league.py --envs 2 --total-rounds 2000 --run-id league_smoke     # quick check

Outputs in results/<run-id>/: BossAgent.onnx, HunterAgent.onnx, boss.pt, hunter.pt, log.csv, config.json,
checkpoints/ (gitignored).
"""

import argparse
import copy
import csv
import atexit
import ctypes
import json
import os
import random
import socket
import struct
import subprocess
import time

import numpy as np
import torch
import torch.nn as nn

from train_ppo import RunningNorm, mlp

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_EXE = os.path.join(REPO, "Unity Project", "Builds", "Windows", "Nemesis.exe")

BOSS_ACT, HUNTER_OBS, HUNTER_ACT = 4, 19, 14
GAME_HUNTER_TIMEOUT = -0.25   # timeout term inside the hunter's episode-end reward (TrainingBridge.cs)


# ── Model ───────────────────────────────────────────────────────────────────
class Agent(nn.Module):
    def __init__(self, n_obs, n_act):
        super().__init__()
        self.n_obs, self.n_act = n_obs, n_act
        self.norm = RunningNorm(n_obs)
        self.actor = mlp(n_obs, n_act)
        self.critic = mlp(n_obs, 1)
        nn.init.orthogonal_(self.actor[-1].weight, 0.01)
        nn.init.zeros_(self.actor[-1].bias)

    def logits(self, obs, mask):
        return self.actor(self.norm(obs)) + (mask - 1.0) * 1e8

    def value(self, obs):
        return self.critic(self.norm(obs)).squeeze(-1)


class OnnxPolicy(nn.Module):
    """Same graph contract as the ML-Agents export the game loads: masked softmax, then Multinomial."""

    def __init__(self, agent):
        super().__init__()
        self.norm, self.actor = agent.norm, agent.actor
        self.register_buffer("version", torch.tensor([3.0]))
        self.register_buffer("memory", torch.tensor([0.0]))
        self.register_buffer("act_shape", torch.tensor([[float(agent.n_act)]]))

    def forward(self, obs_0, action_masks):
        logits = self.actor(self.norm(obs_0))
        logits = logits * action_masks - (1.0 - action_masks) * 1e8
        probs = torch.softmax(logits, dim=-1)
        sampled = torch.multinomial(probs, 1)
        det = torch.argmax(probs, dim=-1, keepdim=True)
        return self.version, self.memory, sampled, self.act_shape, det


def export_onnx(agent, path):
    pol = OnnxPolicy(agent).eval()
    torch.onnx.export(pol, (torch.zeros(1, agent.n_obs), torch.ones(1, agent.n_act)), path, opset_version=15,
                      input_names=["obs_0", "action_masks"],
                      output_names=["version_number", "memory_size", "discrete_actions",
                                    "discrete_action_output_shape", "deterministic_discrete_actions"],
                      dynamic_axes={"obs_0": {0: "batch"}, "action_masks": {0: "batch"},
                                    "discrete_actions": {0: "batch"},
                                    "deterministic_discrete_actions": {0: "batch"}})


# ── Environments ────────────────────────────────────────────────────────────
class Conn:
    def __init__(self, sock, boss_obs):
        self.s = sock
        self.boss_body = struct.Struct(f"<{boss_obs}f{BOSS_ACT}ffii")
        self.hunter_body = struct.Struct(f"<{HUNTER_OBS}f{HUNTER_ACT}ffii")
        self.end_body = struct.Struct("<ffii")
        self.boss_obs = boss_obs

    def _read(self, n):
        buf = b""
        while len(buf) < n:
            chunk = self.s.recv(n - len(buf))
            if not chunk:
                raise ConnectionError("Unity instance closed the connection")
            buf += chunk
        return buf

    def recv(self):
        kind = struct.unpack("<i", self._read(4))[0]
        if kind == 0:
            v = self.boss_body.unpack(self._read(self.boss_body.size))
            k = self.boss_obs
            return kind, np.array(v[:k], np.float32), np.array(v[k:k + BOSS_ACT], np.float32), v[k + BOSS_ACT]
        if kind == 1:
            v = self.hunter_body.unpack(self._read(self.hunter_body.size))
            k = HUNTER_OBS
            return kind, np.array(v[:k], np.float32), np.array(v[k:k + HUNTER_ACT], np.float32), v[k + HUNTER_ACT]
        if kind == 2:
            return (kind,) + self.end_body.unpack(self._read(self.end_body.size))
        raise ValueError(f"unknown message kind {kind}")

    def send(self, a):
        self.s.sendall(struct.pack("<i", int(a)))


def launch(n, exe, base_port, seed, time_scale, boss_obs, hunter_every, log_dir, hunter_lag="8-15", hunter_timer=0, game_args=()):
    procs, conns, servers = [], [], []
    for i in range(n):
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        s.bind(("127.0.0.1", base_port + i))
        s.listen(1)
        servers.append(s)
        args = [exe, "-batchmode", "-nographics", "-nemesisTrain", str(base_port + i),
                "-seed", str(seed * 1000 + i), "-timeScale", str(time_scale), "-obs", str(boss_obs),
                "-hunter", "1", "-hunterEvery", str(hunter_every), "-hunterLag", str(hunter_lag), "-hunterTimer", str(hunter_timer),
                "-logFile", os.path.join(log_dir, f"unity_{i}.log")] + list(game_args)
        # BelowNormal so the desktop and other jobs stay responsive (PC rule, 2026-12-07)
        flags = getattr(subprocess, "BELOW_NORMAL_PRIORITY_CLASS", 0)
        procs.append(subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=flags))
    # A crash in the trainer must not leave instances running (league_test_dash left 10 behind).
    atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])
    for s in servers:
        s.settimeout(120)
        c, _ = s.accept()
        c.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        c.settimeout(120)
        conns.append(Conn(c, boss_obs))
        s.close()
    return procs, conns


# ── Rollout storage: one ordered stream per (env, side) for the learning policy ──
class Streams:
    """Transitions of the *current* policy of one side. A transition's reward arrives with the
    next message for that side (or with the episode end), so the newest entry of each stream is
    pending until then; it is carried into the next rollout."""

    def __init__(self, n_env):
        self.s = [[] for _ in range(n_env)]

    def add(self, e, obs, mask, act, logp, val):
        self.s[e].append({"obs": obs, "mask": mask, "act": act, "logp": logp, "val": val, "rew": 0.0,
                          "done": False, "ready": False})

    def reward(self, e, r, done=False):
        if self.s[e] and not self.s[e][-1]["ready"]:
            t = self.s[e][-1]
            t["rew"] += r
            t["done"] = t["done"] or done
            t["ready"] = True

    def cut(self, e):
        """The learning policy stopped controlling this side (a snapshot or the bot takes over)."""
        if self.s[e] and not self.s[e][-1]["ready"]:
            self.s[e].pop()

    def batch(self, gamma, lam):
        obs, mask, act, logp, adv, ret = [], [], [], [], [], []
        for e, st in enumerate(self.s):
            ready = [t for t in st if t["ready"]]
            pending = [t for t in st if not t["ready"]]
            if not ready:
                continue
            last = 0.0
            advs = [0.0] * len(ready)
            for i in reversed(range(len(ready))):
                t = ready[i]
                if t["done"]:
                    nv, last = 0.0, 0.0
                elif i + 1 < len(ready):
                    nv = ready[i + 1]["val"]
                elif pending:
                    nv = pending[0]["val"]
                else:
                    nv = t["val"]   # stream paused; bootstrap with own value
                delta = t["rew"] + gamma * nv - t["val"]
                last = delta + gamma * lam * (0.0 if t["done"] else 1.0) * last
                advs[i] = last
            for t, a in zip(ready, advs):
                obs.append(t["obs"]); mask.append(t["mask"]); act.append(t["act"]); logp.append(t["logp"])
                adv.append(a); ret.append(a + t["val"])
            self.s[e] = pending
        if not obs:
            return None
        return (torch.from_numpy(np.stack(obs)), torch.from_numpy(np.stack(mask)), torch.tensor(act),
                torch.tensor(logp, dtype=torch.float32), torch.tensor(adv, dtype=torch.float32),
                torch.tensor(ret, dtype=torch.float32))


def ppo_update(agent, opt, data, a, epochs=None, minibatch=None):
    o, m, act, old_logp, adv, ret = data
    n = o.shape[0]
    epochs, minibatch = epochs or a.epochs, minibatch or a.minibatch
    pl = vl = en = kl = 0.0
    if n < 8:   # too few samples to normalise advantages; keep the policy as it is
        return pl, vl, en, n, kl
    # Equal-size minibatches: a leftover chunk can hold a single sample, whose advantage std is NaN
    # (this broke the boss at 256 in league_test_dash). k chunks of about n / k samples each instead.
    k = max(1, round(n / minibatch))
    for _ in range(epochs):
        for mb in torch.randperm(n).chunk(k):
            dist = torch.distributions.Categorical(logits=agent.logits(o[mb], m[mb]))
            logp = dist.log_prob(act[mb])
            ratio = torch.exp(logp - old_logp[mb])
            ad = adv[mb]
            ad = (ad - ad.mean()) / (ad.std() + 1e-8)
            p_loss = -torch.min(ratio * ad, torch.clamp(ratio, 1 - a.clip, 1 + a.clip) * ad).mean()
            v_loss = 0.5 * (agent.value(o[mb]) - ret[mb]).pow(2).mean()
            ent = dist.entropy().mean()
            loss = p_loss + a.vf * v_loss - a.ent * ent
            opt.zero_grad()
            loss.backward()
            nn.utils.clip_grad_norm_(agent.parameters(), 0.5)
            opt.step()
            pl, vl, en = p_loss.item(), v_loss.item(), ent.item()
            kl = (old_logp[mb] - logp).mean().item()
    with torch.no_grad():
        agent.norm.update(o)
    return pl, vl, en, n, kl


# ── Machine guard: this runs on Ray's gaming PC ─────────────────────────────
GAMES = ("gta5_enhanced", "gta5", "playgtav", "nexusanima", "genshinimpact", "yuanshen", "obs64")


class _MemStatus(ctypes.Structure):
    _fields_ = [("dwLength", ctypes.c_ulong), ("dwMemoryLoad", ctypes.c_ulong),
                ("ullTotalPhys", ctypes.c_ulonglong), ("ullAvailPhys", ctypes.c_ulonglong),
                ("ullTotalPageFile", ctypes.c_ulonglong), ("ullAvailPageFile", ctypes.c_ulonglong),
                ("ullTotalVirtual", ctypes.c_ulonglong), ("ullAvailVirtual", ctypes.c_ulonglong),
                ("ullAvailExtendedVirtual", ctypes.c_ulonglong)]


def memory_gb():
    """(free physical GB, committed GB)."""
    m = _MemStatus()
    m.dwLength = ctypes.sizeof(m)
    ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m))
    return m.ullAvailPhys / 2**30, (m.ullTotalPageFile - m.ullAvailPageFile) / 2**30


class _ProcMem(ctypes.Structure):
    _fields_ = [("cb", ctypes.c_ulong), ("PageFaultCount", ctypes.c_ulong),
                ("PeakWorkingSetSize", ctypes.c_size_t), ("WorkingSetSize", ctypes.c_size_t),
                ("QuotaPeakPagedPoolUsage", ctypes.c_size_t), ("QuotaPagedPoolUsage", ctypes.c_size_t),
                ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t), ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
                ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t)]


def private_gb(pid=None):
    """Private (committed) memory of a process in GB; this trainer when pid is None."""
    k, ps = ctypes.windll.kernel32, ctypes.windll.psapi
    k.OpenProcess.restype = ctypes.c_void_p
    k.CloseHandle.argtypes = [ctypes.c_void_p]
    ps.GetProcessMemoryInfo.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
    h = k.OpenProcess(0x1000, False, os.getpid() if pid is None else pid)  # QUERY_LIMITED_INFORMATION
    if not h:
        return float("nan")
    m = _ProcMem()
    m.cb = ctypes.sizeof(m)
    ok = ps.GetProcessMemoryInfo(h, ctypes.byref(m), m.cb)
    k.CloseHandle(h)
    return m.PagefileUsage / 2**30 if ok else float("nan")


def running_game():
    try:
        out = subprocess.run(["tasklist", "/fo", "csv", "/nh"], capture_output=True, text=True, timeout=20).stdout
    except (OSError, subprocess.TimeoutExpired):
        return None
    for line in out.splitlines():
        name = line.split(",")[0].strip('"').lower()
        if name.endswith(".exe"):
            name = name[:-4]
        if name in GAMES:
            return name
    return None


def widen(state, n_obs):
    """Load an agent trained with fewer inputs: new inputs get zero weights (mean 0, var 1 in the
    normaliser), so the widened network starts out choosing exactly as the old one did."""
    old = state["norm.mean"].shape[0]
    if old == n_obs:
        return state
    assert old < n_obs, f"boss-init has {old} inputs, more than --obs {n_obs}"
    state = dict(state)
    extra = n_obs - old
    state["norm.mean"] = torch.cat([state["norm.mean"], torch.zeros(extra)])
    state["norm.var"] = torch.cat([state["norm.var"], torch.ones(extra)])
    for k in ("actor.0.weight", "critic.0.weight"):
        w = state[k]
        state[k] = torch.cat([w, torch.zeros(w.shape[0], extra)], 1)
    print(f"boss-init widened from {old} to {n_obs} inputs (new inputs start at zero weight)", flush=True)
    return state


def frozen(agent):
    c = copy.deepcopy(agent)
    for p in c.parameters():
        p.requires_grad_(False)
    return c.eval()


# ── Training ────────────────────────────────────────────────────────────────
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default=DEFAULT_EXE)
    ap.add_argument("--envs", type=int, default=12)
    ap.add_argument("--total-rounds", type=int, default=10_000_000, help="one message per env per round")
    ap.add_argument("--max-hours", type=float, default=3.0)
    ap.add_argument("--rounds-per-update", type=int, default=512)
    ap.add_argument("--epochs", type=int, default=4)
    ap.add_argument("--minibatch", type=int, default=1024)
    ap.add_argument("--lr", type=float, default=3e-4)
    # The boss decides only when idle, so it gets about 15% of the hunter's samples per update.
    # With one shared minibatch size it got 4 gradient steps per update against the hunter's 12.
    # A smaller boss minibatch gives both sides about the same number of steps.
    ap.add_argument("--boss-epochs", type=int, default=4)
    ap.add_argument("--boss-minibatch", type=int, default=256)
    ap.add_argument("--gamma", type=float, default=0.99)
    ap.add_argument("--hunter-gamma", type=float, default=0.995, help="hunter decides ~5x more often")
    ap.add_argument("--lam", type=float, default=0.95)
    ap.add_argument("--clip", type=float, default=0.2)
    ap.add_argument("--ent", type=float, default=0.01)
    ap.add_argument("--vf", type=float, default=0.5)
    ap.add_argument("--time-scale", type=float, default=100)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--port", type=int, default=6300)
    ap.add_argument("--run-id", default="league_v6")
    ap.add_argument("--obs", type=int, default=20, choices=[14, 18, 20],
                    help="boss inputs (18 = with opponent profile, 20 = also the hunter's dash ready / invulnerable)")
    ap.add_argument("--hunter-lag", default="8-15",
                    help="hunter reaction delay in physics steps for what it sees of the boss, min-max; 0 = off")
    ap.add_argument("--hunter-timer", type=int, default=0, choices=[0, 1],
                    help="1 = hunter sees the exact time left in the boss's state (input 12); 0 = hidden (D-023)")
    ap.add_argument("--hunter-every", type=int, default=10, help="physics steps per hunter decision (10 = 0.2 s)")
    ap.add_argument("--boss-init", default=None, help="start the boss from a train_ppo.py agent.pt (same --obs)")
    ap.add_argument("--hunter-init", default=None, help="start the hunter from a league hunter.pt")
    ap.add_argument("--freeze-boss", action="store_true", help="never update the boss (exploitability test)")
    ap.add_argument("--game-args", default="", help="extra game arguments, e.g. \"-legacySpecial 1\"")
    ap.add_argument("--snapshot-every", type=int, default=10, help="updates")
    ap.add_argument("--pool-size", type=int, default=8)
    ap.add_argument("--p-scripted", type=float, default=0.15)
    ap.add_argument("--p-past-hunter", type=float, default=0.2)
    ap.add_argument("--p-past-boss", type=float, default=0.15)
    ap.add_argument("--checkpoint-every", type=int, default=20, help="updates")
    ap.add_argument("--hunter-timeout", type=float, default=-1.0,
                    help="hunter reward for a timeout (the game sends -0.25; -1 = same as a loss, D-021)")
    ap.add_argument("--hunter-reward", choices=["python", "game"], default="python",
                    help="python: HP-weighted shaping from the hunter's observations; game: TrainingBridge's")
    ap.add_argument("--hunter-dealt-weight", type=float, default=3.0,
                    help="weight on boss HP fraction removed (boss 300 HP / hunter 100 HP = 3: even trades score 0)")
    ap.add_argument("--p-easy-start", type=float, default=0.3)
    ap.add_argument("--p-easy-end", type=float, default=0.05)
    ap.add_argument("--easy-updates", type=int, default=300, help="updates over which the easy-boss share falls")
    ap.add_argument("--hunter-step-cost", type=float, default=0.003,
                    help="cost per hunter decision; 0.003 x ~450 decisions = about -1.35 over a full 90 s fight")
    ap.add_argument("--guard-secs", type=float, default=15, help="how often to check for games and memory")
    ap.add_argument("--min-free-gb", type=float, default=8.0, help="drop an instance below this free RAM")
    ap.add_argument("--max-commit-gb", type=float, default=45.0, help="drop an instance above this commit")
    ap.add_argument("--min-envs", type=int, default=4, help="stop the run instead of going below this")
    a = ap.parse_args()

    out = os.path.join(REPO, "results", a.run_id)
    os.makedirs(os.path.join(out, "checkpoints"), exist_ok=True)
    os.makedirs(os.path.join(out, "unity_logs"), exist_ok=True)
    with open(os.path.join(out, "config.json"), "w") as f:
        json.dump(vars(a), f, indent=2)

    random.seed(a.seed)
    torch.manual_seed(a.seed)
    np.random.seed(a.seed)
    torch.set_num_threads(2)
    if os.name == "nt":   # the trainer itself at BelowNormal too
        import ctypes
        ctypes.windll.kernel32.SetPriorityClass(ctypes.windll.kernel32.GetCurrentProcess(), 0x4000)

    boss = Agent(a.obs, BOSS_ACT)
    if a.boss_init:
        boss.load_state_dict(widen(torch.load(a.boss_init), a.obs))
    hunter = Agent(HUNTER_OBS, HUNTER_ACT)
    if a.hunter_init:
        hunter.load_state_dict(torch.load(a.hunter_init))
    boss_opt = torch.optim.Adam(boss.parameters(), lr=a.lr, eps=1e-5)
    hunter_opt = torch.optim.Adam(hunter.parameters(), lr=a.lr, eps=1e-5)
    boss_pool, hunter_pool = [frozen(boss)], [frozen(hunter)]
    # Curriculum (D-021): an untrained, near-uniform boss the new hunter can actually beat, so it sees
    # wins and learns to attack. Its share falls from --p-easy-start to --p-easy-end over --easy-updates.
    easy_boss = frozen(Agent(a.obs, BOSS_ACT))
    hunter_prev = [None] * a.envs   # (own HP frac, boss HP frac) at the hunter's last decision, per env

    procs, conns = launch(a.envs, a.exe, a.port, a.seed, a.time_scale, a.obs, a.hunter_every,
                          os.path.join(out, "unity_logs"), a.hunter_lag, a.hunter_timer, a.game_args.split())
    n = a.envs
    bs, hs = Streams(n), Streams(n)
    # Per env: who controls each side this fight. None = the learning policy.
    boss_ctl = [None] * n
    hunter_ctl = ["current"] * n    # "current", a frozen Agent, or "scripted"

    def p_easy():
        return max(a.p_easy_end, a.p_easy_start - (a.p_easy_start - a.p_easy_end) * upd / max(1, a.easy_updates))

    def assign(e):
        if random.random() < p_easy():
            boss_ctl[e], hunter_ctl[e] = easy_boss, "current"
            return
        r = random.random()
        if r < a.p_scripted:
            boss_ctl[e], hunter_ctl[e] = None, "scripted"
        elif r < a.p_scripted + a.p_past_hunter and len(hunter_pool) > 1:
            boss_ctl[e], hunter_ctl[e] = None, random.choice(hunter_pool[:-1])
        elif r < a.p_scripted + a.p_past_hunter + a.p_past_boss and len(boss_pool) > 1:
            boss_ctl[e], hunter_ctl[e] = random.choice(boss_pool[:-1]), "current"
        else:
            boss_ctl[e], hunter_ctl[e] = None, "current"

    log = open(os.path.join(out, "log.csv"), "w", newline="")
    w = csv.writer(log)
    w.writerow(["update", "rounds", "minutes", "fights", "boss_win_vs_current", "hunter_win_vs_current",
                "timeout_vs_current", "boss_win_vs_scripted", "boss_special_share", "boss_attack_share",
                "boss_dodge_share", "hunter_attack_share", "hunter_dash_share", "boss_samples", "hunter_samples",
                "boss_entropy", "hunter_entropy", "pool",
                "free_gb", "commit_gb", "trainer_gb", "instances_gb", "instances", "hunter_win_vs_easy", "p_easy",
                "boss_kl", "hunter_kl"])

    start = time.time()
    rounds, upd = 0, 0
    stats = {"cur": [], "scr": [], "easy": [], "boss_act": np.zeros(BOSS_ACT), "hunter_act": np.zeros(HUNTER_ACT)}
    alive = list(range(n))
    stop_reason = "total rounds reached"
    next_guard = 0.0
    events = []

    def drop(e, why):
        why += f"; trainer {private_gb():.2f} GB, instances {sum(private_gb(procs[i].pid) for i in alive):.2f} GB"
        alive.remove(e)
        try:
            procs[e].kill()
        except OSError:
            pass
        events.append({"minute": round((time.time() - start) / 60, 1), "env": e, "why": why})
        print(f"instance {e} stopped: {why}; {len(alive)} left", flush=True)

    while rounds < a.total_rounds:
        if time.time() >= next_guard:
            next_guard = time.time() + a.guard_secs
            game = running_game()
            if game or os.path.exists(os.path.join(out, "STOP")):
                stop_reason = f"game started: {game}" if game else "STOP file"
                for p in procs:     # stop every instance at once; do not wait for the fight to end
                    try:
                        p.kill()
                    except OSError:
                        pass
                print(f"stopping: {stop_reason}", flush=True)
                break
            free, commit = memory_gb()
            if free < a.min_free_gb or commit > a.max_commit_gb:
                if len(alive) <= a.min_envs:
                    stop_reason = f"memory: {free:.1f} GB free, {commit:.1f} GB committed at {len(alive)} instances"
                    for p in procs:
                        p.kill()
                    print(f"stopping: {stop_reason}", flush=True)
                    break
                drop(alive[-1], f"memory: {free:.1f} GB free, {commit:.1f} GB committed")
        # One message per env, grouped by who must answer, then answered in batches.
        msgs = {}
        for e in list(alive):
            try:
                msgs[e] = conns[e].recv()
            except (OSError, ConnectionError, struct.error) as ex:
                drop(e, f"connection lost ({ex})")
        if not alive:
            stop_reason = "all instances lost"
            break
        replies = {}
        groups = {}
        for e, m in msgs.items():
            kind = m[0]
            if kind == 2:
                _, boss_r, hunter_r, outcome, hunter_was_agent = m
                if a.hunter_reward == "game":
                    if outcome == 3:    # league_v6: at -0.25 the hunter learned to stall (D-021)
                        hunter_r += a.hunter_timeout - GAME_HUNTER_TIMEOUT
                else:
                    own, bhp = hunter_prev[e] or (1.0, 1.0)
                    if outcome == 1:      # boss win: the rest of the hunter's HP is gone
                        hunter_r = -own - 1.0
                    elif outcome == 2:    # hunter win: the rest of the boss's HP is gone
                        hunter_r = a.hunter_dealt_weight * bhp + 1.0
                    else:
                        hunter_r = a.hunter_timeout
                hunter_prev[e] = None
                if boss_ctl[e] is None:
                    bs.reward(e, boss_r, done=True)
                if hunter_was_agent and hunter_ctl[e] == "current":
                    hs.reward(e, hunter_r, done=True)
                if hunter_ctl[e] == "scripted":
                    stats["scr"].append(outcome)
                elif boss_ctl[e] is easy_boss and hunter_ctl[e] == "current":
                    stats["easy"].append(outcome)
                elif boss_ctl[e] is None and hunter_ctl[e] == "current":
                    stats["cur"].append(outcome)
                old_boss, old_hunter = boss_ctl[e], hunter_ctl[e]
                assign(e)
                if old_boss is None and boss_ctl[e] is not None:
                    bs.cut(e)
                if old_hunter == "current" and hunter_ctl[e] != "current":
                    hs.cut(e)
                replies[e] = 0 if hunter_ctl[e] == "scripted" else 1
                continue
            _, obs, mask, rew = m
            if kind == 0:
                if boss_ctl[e] is None:
                    bs.reward(e, rew)
                key = ("boss", id(boss_ctl[e]) if boss_ctl[e] is not None else "cur")
                pol = boss if boss_ctl[e] is None else boss_ctl[e]
            else:
                if a.hunter_reward == "python":
                    # The game scores both sides as fractions of their own max HP (boss 300, hunter 100),
                    # so one boss hit cost the hunter 3x what one hunter hit earned: running paid (D-021).
                    own, bhp = float(obs[5]), float(obs[6])
                    p_own, p_bhp = hunter_prev[e] or (1.0, 1.0)
                    rew = a.hunter_dealt_weight * (p_bhp - bhp) - (p_own - own)
                    hunter_prev[e] = (own, bhp)
                if hunter_ctl[e] == "current":
                    # Cost of time: a timeout penalty 90 s away is discounted to ~10% at gamma 0.995,
                    # so without this the hunter still prefers running to fighting (league_v7, D-021).
                    hs.reward(e, rew - a.hunter_step_cost)
                key = ("hunter", "cur" if hunter_ctl[e] == "current" else id(hunter_ctl[e]))
                pol = hunter if hunter_ctl[e] == "current" else hunter_ctl[e]
            groups.setdefault(key, (pol, []))[1].append((e, obs, mask))

        for (side, who), (pol, items) in groups.items():
            o = torch.from_numpy(np.stack([x[1] for x in items]))
            mk = torch.from_numpy(np.stack([x[2] for x in items]))
            with torch.no_grad():
                dist = torch.distributions.Categorical(logits=pol.logits(o, mk))
                act = dist.sample()
                logp = dist.log_prob(act)
                val = pol.value(o) if who == "cur" else None
            for j, (e, ob, ma) in enumerate(items):
                replies[e] = int(act[j])
                if who == "cur":
                    st = bs if side == "boss" else hs
                    st.add(e, ob, ma, int(act[j]), float(logp[j]), float(val[j]))
                    (stats["boss_act"] if side == "boss" else stats["hunter_act"])[int(act[j])] += 1

        for e in list(msgs):
            try:
                conns[e].send(replies[e])
            except OSError as ex:
                drop(e, f"connection lost ({ex})")
        rounds += 1

        if rounds % a.rounds_per_update == 0:
            upd += 1
            frac = 1.0 - min(1.0, rounds / a.total_rounds)
            for opt in (boss_opt, hunter_opt):
                for g in opt.param_groups:
                    g["lr"] = a.lr * max(frac, 0.1)
            bd = bs.batch(a.gamma, a.lam)
            hd = hs.batch(a.hunter_gamma, a.lam)
            # --freeze-boss: exploitability test, only the hunter learns against a fixed boss
            b_res = ppo_update(boss, boss_opt, bd, a, a.boss_epochs, a.boss_minibatch) if bd is not None and not a.freeze_boss else (0, 0, 0, 0, 0)
            h_res = ppo_update(hunter, hunter_opt, hd, a) if hd is not None else (0, 0, 0, 0, 0)

            if upd % a.snapshot_every == 0:
                boss_pool.append(frozen(boss))
                hunter_pool.append(frozen(hunter))
                # keep the oldest (diverse starting point) and the most recent ones
                while len(boss_pool) > a.pool_size:
                    boss_pool.pop(1)
                while len(hunter_pool) > a.pool_size:
                    hunter_pool.pop(1)

            cur, scr = stats["cur"], stats["scr"]
            rate = lambda xs, v: (sum(1 for x in xs if x == v) / len(xs)) if xs else float("nan")
            ba = stats["boss_act"] / max(1, stats["boss_act"].sum())
            ha = stats["hunter_act"] / max(1, stats["hunter_act"].sum())
            minutes = (time.time() - start) / 60
            row = [upd, rounds, f"{minutes:.1f}", len(cur) + len(scr),
                   f"{rate(cur, 1):.3f}", f"{rate(cur, 2):.3f}", f"{rate(cur, 3):.3f}", f"{rate(scr, 1):.3f}",
                   f"{ba[3]:.3f}", f"{ba[1]:.3f}", f"{ba[2]:.3f}",
                   f"{ha[9] + ha[10]:.3f}", f"{ha[11] + ha[12] + ha[13]:.3f}",
                   b_res[3], h_res[3], f"{b_res[2]:.3f}", f"{h_res[2]:.3f}", len(hunter_pool)]
            free, commit = memory_gb()
            row += [f"{free:.2f}", f"{commit:.2f}", f"{private_gb():.2f}",
                    f"{sum(private_gb(procs[e].pid) for e in alive):.2f}", len(alive),
                    f"{rate(stats['easy'], 2):.3f}", f"{p_easy():.3f}",
                    f"{b_res[4]:.4f}", f"{h_res[4]:.4f}"]
            w.writerow(row)
            log.flush()
            print(f"upd {upd} rounds {rounds} {minutes:.1f} min | vs current hunter: boss {row[4]} hunter {row[5]} "
                  f"timeout {row[6]} | vs bot: boss {row[7]} | boss special {row[8]} | "
                  f"hunter vs easy boss {rate(stats['easy'], 2):.3f} | pool {len(hunter_pool)}", flush=True)
            stats = {"cur": [], "scr": [], "easy": [], "boss_act": np.zeros(BOSS_ACT), "hunter_act": np.zeros(HUNTER_ACT)}

            if upd % a.checkpoint_every == 0:
                ck = os.path.join(out, "checkpoints")
                torch.save(boss.state_dict(), os.path.join(ck, f"boss_{rounds}.pt"))
                torch.save(hunter.state_dict(), os.path.join(ck, f"hunter_{rounds}.pt"))
                export_onnx(boss, os.path.join(ck, f"BossAgent_{rounds}.onnx"))
                export_onnx(hunter, os.path.join(ck, f"HunterAgent_{rounds}.onnx"))
            if minutes / 60 > a.max_hours:
                stop_reason = "time limit reached"
                print("time limit reached", flush=True)
                break

    export_onnx(boss, os.path.join(out, "BossAgent.onnx"))
    export_onnx(hunter, os.path.join(out, "HunterAgent.onnx"))
    torch.save(boss.state_dict(), os.path.join(out, "boss.pt"))
    torch.save(hunter.state_dict(), os.path.join(out, "hunter.pt"))
    with open(os.path.join(out, "run_end.json"), "w") as f:
        json.dump({"stop_reason": stop_reason, "updates": upd, "rounds": rounds,
                   "minutes": round((time.time() - start) / 60, 1), "instances_left": len(alive),
                   "instance_events": events}, f, indent=2)
    print(f"done: {stop_reason}", flush=True)
    for e, c in enumerate(conns):
        try:
            if e in alive:
                c.send(-1)
            c.s.close()
        except OSError:
            pass
    for p in procs:
        try:
            p.wait(timeout=10)
        except subprocess.TimeoutExpired:
            p.kill()
    log.close()
    print(f"done: {rounds} rounds in {(time.time() - start) / 60:.1f} min -> {out}", flush=True)


if __name__ == "__main__":
    main()
