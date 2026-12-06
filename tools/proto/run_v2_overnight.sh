#!/usr/bin/env bash
# ProtoTrain_v2 (8.4x7.0m rooftop + pure Newtonian lift + 2x KO resistance + counter-attacking bot + punch-cancel fix)
# Overnight Master Queue (~3h 50m total, finishes ~08:50):
#   Batch 1~2: Main 4-arm MLP 3M (0 Base s1-2, 2 GoalObs s1-2, 1 WinCur s1-2, 1+2 s1-2)
#   Batch 3  : Main 1 & 1+2 s3 completion + -moves 1 (1_win s1, 12_win s1)
#   Batch 4  : -moves 1 completion (0_base s1, 1_win s2, 12_win s2-3)
#   Batch 5  : Appendix representative large backbones on v2 (1+2, 3M): BroResNet, FT-Transformer, 4L Mamba
#   Batch 6  : 2-stage Full-Rooftop Self-Play (ML-Agents: 1.5M warmup -> 3M selfplay 50% + bots 50%)
#   Batch 7  : Morning summary table + 6 highlight demo videos
set -euo pipefail

BASE="$HOME/remote/rf-proto"
PY="$HOME/remote/ragdollfight/ml/.venv/bin/python"
MLA="$HOME/remote/ragdollfight/ml/.venv/bin/mlagents-learn"
ENV="$BASE/env_v2/ProtoTrain_v2.x86_64"
RES="$BASE/ml_results"
SCRIPT="$BASE/tools/proto/ppo_custom.py"
REC="$BASE/tools/proto/record_rl.py"
LOG="$BASE/queue_v2_overnight.log"

log() { echo "[$(date '+%F %T')] $*" | tee -a "$LOG"; }

cleanup_procs() {
  pkill -9 -f "ppo_custom.py" 2>/dev/null || true
  pkill -9 -f "ProtoTrain_v2.x86_64" 2>/dev/null || true
  sleep 2
}

run_batch() {
  local batch_name="$1"
  local num_envs="$2"
  local arenas="$3"
  shift 3
  log "=== START $batch_name ==="
  local pids=()
  for spec in "$@"; do
    # spec = run_id:backbone:wallCur:wallMode:goalObs:moves:seed:port
    IFS=: read -r run_id bb wc wm go mv sd port <<< "$spec"
    rm -rf "$RES/$run_id" "$BASE/log_${run_id}.txt"
    log "  LAUNCH $run_id (bb=$bb wallCur=$wc wallMode=$wm goalObs=$go moves=$mv seed=$sd port=$port)"
    "$PY" "$SCRIPT" \
      --run-id="$run_id" --backbone="$bb" --separate-critic=1 --beta-schedule=linear \
      --wallCur="$wc" --wall-mode="$wm" --win-wall-max=0.50 \
      --goalObs="$go" --pbrs=0 --moves="$mv" --moves-init-bias=-2.5 \
      --env-path="$ENV" --results-dir="$RES" \
      --num-envs="$num_envs" --arenas="$arenas" --time-scale=35 --base-port="$port" --seed="$sd" \
      --max-steps=3000000 --save-every=1000000 \
      --buffer-size=20480 --batch-size=2048 --seq-len=32 --num-epochs=3 \
      --lr=3e-4 --beta=1.5e-3 --gamma=0.995 --gae-lambda=0.95 \
      --summary-freq=20000 \
      > "$BASE/log_${run_id}.txt" 2>&1 &
    pids+=($!)
  done
  local fail=0
  for p in "${pids[@]}"; do
    wait "$p" || fail=1
  done
  log "=== END $batch_name (fail=$fail) ==="
  cleanup_procs
}

cleanup_procs
log "OVERNIGHT V2 QUEUE START (8.4x7.0m rooftop, pure Newtonian lift, 2x KO resistance, counter-bot)"

# Batch 1: Main 4-arm seed 1 (MLP 3M)
run_batch "Batch 1 (Main 4-arm s1, 3M)" 3 25 \
  "v2_0_base_s1:mlp:0:step:0:0:1:5100" \
  "v2_2_obs_s1:mlp:0:step:1:0:1:5115" \
  "v2_1_win_s1:mlp:1:win:0:0:1:5130" \
  "v2_12_win_s1:mlp:1:win:1:0:1:5145"

# Batch 2: Main 4-arm seed 2 (MLP 3M)
run_batch "Batch 2 (Main 4-arm s2, 3M)" 3 25 \
  "v2_0_base_s2:mlp:0:step:0:0:2:5100" \
  "v2_2_obs_s2:mlp:0:step:1:0:2:5115" \
  "v2_1_win_s2:mlp:1:win:0:0:2:5130" \
  "v2_12_win_s2:mlp:1:win:1:0:2:5145"

# Batch 3: Main 1 & 1+2 s3 + -moves 1 start (MLP 3M)
run_batch "Batch 3 (1 & 1+2 s3 + -moves 1 start, 3M)" 3 25 \
  "v2_1_win_s3:mlp:1:win:0:0:3:5100" \
  "v2_12_win_s3:mlp:1:win:1:0:3:5115" \
  "v2_mov_1_win_s1:mlp:1:win:0:1:1:5130" \
  "v2_mov_12_win_s1:mlp:1:win:1:1:1:5145"

# Batch 4: -moves 1 completion (MLP 3M)
run_batch "Batch 4 (-moves 1 completion, 3M)" 3 25 \
  "v2_mov_0_base_s1:mlp:0:step:0:1:1:5100" \
  "v2_mov_1_win_s2:mlp:1:win:0:1:2:5115" \
  "v2_mov_12_win_s2:mlp:1:win:1:1:2:5130" \
  "v2_mov_12_win_s3:mlp:1:win:1:1:3:5145"

# Batch 5: Appendix representative large backbones on v2 (1+2, 3M, 3 concurrent x 3x35)
run_batch "Batch 5 (Appendix 3 large backbones on v2 1+2, 3M)" 3 35 \
  "v2_arch_bro_resnet_3M:bro_resnet:1:win:1:0:1:5100" \
  "v2_arch_ft_transformer_3M:ft_transformer:1:win:1:0:1:5115" \
  "v2_arch_mamba_3M:deep_mamba:1:win:1:0:1:5130"

# Batch 6: 2-stage Full-Rooftop Self-Play via ML-Agents (1.5M warmup -> 3M selfplay)
log "=== START Batch 6 (v2 2-stage Self-Play: 1.5M warmup -> 3M SP) ==="
export PYTHONUTF8=1
rm -rf "$RES/v2_sp_pre_12" "$RES/v2_sp_12_3M"
"$MLA" "$BASE/ml/config/proto_v2_pre_12.yaml" \
  --run-id=v2_sp_pre_12 --results-dir="$RES" --base-port=5200 --seed=1 --torch-device=cuda --force \
  > "$BASE/log_v2_sp_pre_12.txt" 2>&1 || log "WARN v2_sp_pre_12 failed"
cleanup_procs

if [ -d "$RES/v2_sp_pre_12" ]; then
  "$MLA" "$BASE/ml/config/proto_v2_sp_12.yaml" \
    --run-id=v2_sp_12_3M --initialize-from=v2_sp_pre_12 --results-dir="$RES" --base-port=5210 --seed=1 --torch-device=cuda --force \
    > "$BASE/log_v2_sp_12_3M.txt" 2>&1 || log "WARN v2_sp_12_3M failed"
  cleanup_procs
fi
log "=== END Batch 6 ==="

# Batch 7: Morning Summary Table + Highlight Videos
log "=== START Batch 7 (Summary + Highlight Videos) ==="
"$PY" - << "PY" | tee "$BASE/v2_overnight_summary.txt"
import os, glob, numpy as np
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

base = os.path.expanduser("~/remote/rf-proto/ml_results")
groups = [
    ("0: Baseline (3M)",            ["v2_0_base_s1", "v2_0_base_s2"]),
    ("2: GoalObs Only (3M)",        ["v2_2_obs_s1", "v2_2_obs_s2"]),
    ("1: WinCur (3M)",              ["v2_1_win_s1", "v2_1_win_s2", "v2_1_win_s3"]),
    ("1+2: WinCur+GoalObs (3M)",    ["v2_12_win_s1", "v2_12_win_s2", "v2_12_win_s3"]),
    ("Mov 0: Base+Moves (3M)",      ["v2_mov_0_base_s1"]),
    ("Mov 1: WinCur+Moves (3M)",    ["v2_mov_1_win_s1", "v2_mov_1_win_s2"]),
    ("Mov 1+2: Full+Moves (3M)",    ["v2_mov_12_win_s1", "v2_mov_12_win_s2", "v2_mov_12_win_s3"]),
    ("Arch: BroResNet 1+2 (3M)",    ["v2_arch_bro_resnet_3M"]),
    ("Arch: FT-Trans 1+2 (3M)",     ["v2_arch_ft_transformer_3M"]),
    ("Arch: 4L Mamba 1+2 (3M)",     ["v2_arch_mamba_3M"]),
    ("SP Pre (1.5M)",               ["v2_sp_pre_12"]),
    ("SP 2-Stage (3M)",             ["v2_sp_12_3M"]),
]

def read_run(run_id):
    evs = sorted(glob.glob(f"{base}/{run_id}/**/events.out.tfevents.*", recursive=True))
    if not evs: return None
    ea = EventAccumulator(evs[-1]); ea.Reload()
    avail = set(ea.Tags().get("scalars", []))
    out = {}
    for k in ["Proto/Win", "Proto/Loss", "Proto/Timeout", "Proto/GripTime", "Proto/LiftTime",
              "Proto/OppKO", "Proto/SelfKO", "Proto/WallScale",
              "Action/JumpRate", "Action/KickRate", "Action/HeadbuttRate"]:
        if k in avail:
            vals = ea.Scalars(k)[-5:]
            out[k] = float(np.mean([v.value for v in vals]))
    return out

print(f"{'Condition':28s} | {'N':>1s} | {'Win (mean+-sd)':>15s} | {'Loss':>6s} | {'T/O':>6s} | {'Grip':>5s} | {'Lift':>5s} | {'OppKO':>5s} | {'J/K/H %':>14s}")
print("-" * 112)
for label, rids in groups:
    ms = [read_run(r) for r in rids]
    ms = [m for m in ms if m and "Proto/Win" in m]
    if not ms:
        print(f"{label:28s} | 0 | MISSING")
        continue
    def stat(k):
        xs = [m[k] for m in ms if k in m]
        return (float(np.mean(xs)), float(np.std(xs))) if xs else (float("nan"), 0.0)
    wm, ws = stat("Proto/Win")
    lm, _  = stat("Proto/Loss")
    tm, _  = stat("Proto/Timeout")
    gm, _  = stat("Proto/GripTime")
    lim, _ = stat("Proto/LiftTime")
    ok, _  = stat("Proto/OppKO")
    j, _ = stat("Action/JumpRate"); kk, _ = stat("Action/KickRate"); hb, _ = stat("Action/HeadbuttRate")
    jkh = f"{j*100:4.1f}/{kk*100:4.1f}/{hb*100:4.1f}" if not np.isnan(j) else "      -       "
    print(f"{label:28s} | {len(ms):1d} | {wm*100:6.1f}% +- {ws*100:4.1f}% | {lm*100:5.1f}% | {tm*100:5.1f}% | {gm:5.2f} | {lim:5.2f} | {ok:5.2f} | {jkh:>14s}")
PY

mkdir -p "$BASE/v2_videos"
record_one() {
  local name="$1" model="$2" goalObs="$3" moves="$4" port="$5"
  if [ -f "$model" ]; then
    log "  RECORD $name"
    xvfb-run -a -s "-screen 0 1280x720x24" "$PY" "$REC" \
      --env "$ENV" --model "$model" --out "$BASE/v2_videos/${name}.mp4" \
      --episodes 5 --bot Fsm --goalObs "$goalObs" --moves "$moves" --port "$port" --seed 42 \
      > "$BASE/v2_videos/${name}.log" 2>&1 || log "WARN record $name failed"
  fi
}

record_one "v2_0_base_3M"   "$RES/v2_0_base_s1/ProtoFighter.pt"      0 0 5260
record_one "v2_1_win_3M"    "$RES/v2_1_win_s1/ProtoFighter.pt"       0 0 5261
record_one "v2_12_win_3M"   "$RES/v2_12_win_s1/ProtoFighter.pt"      1 0 5262
record_one "v2_mov_12_3M"   "$RES/v2_mov_12_win_s1/ProtoFighter.pt"  1 1 5263
record_one "v2_mamba_12_3M" "$RES/v2_arch_mamba_3M/ProtoFighter.pt"  1 0 5264
record_one "v2_sp_12_3M"    "$RES/v2_sp_12_3M/ProtoFighter.onnx"     1 0 5265

log "=== OVERNIGHT V2 QUEUE ALL DONE ==="
