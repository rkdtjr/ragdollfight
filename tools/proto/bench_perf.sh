#!/bin/bash
# home-ts CPU/GPU 처리량(SPS) 체계적 벤치마크 (안전 타임아웃 포함)
set -e
source "$(dirname "$0")/env.sh"
MLAGENTS="$HOME/remote/ragdollfight/ml/.venv/bin/mlagents-learn"
OUT="$PROJ/bench_results"
mkdir -p "$OUT"
export PYTHONUTF8=1

kill_all() {
  pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
  pkill -9 -f "bench_results/cfg_" 2>/dev/null || true
}

make_cfg() {
  local path=$1 num_envs=$2 arenas=$3 threaded=$4 timescale=$5
  cat > "$path" <<EOF
behaviors:
  ProtoFighter:
    trainer_type: ppo
    hyperparameters:
      batch_size: 2048
      buffer_size: 20480
      learning_rate: 3.0e-4
      beta: 1.5e-3
      epsilon: 0.2
      lambd: 0.95
      num_epoch: 3
      learning_rate_schedule: linear
    network_settings:
      normalize: true
      hidden_units: 256
      num_layers: 2
    reward_signals:
      extrinsic:
        gamma: 0.995
        strength: 1.0
    max_steps: 120000
    time_horizon: 256
    summary_freq: 20000
    threaded: $threaded
env_settings:
  env_path: $PROJ/env/ProtoTrain.x86_64
  num_envs: $num_envs
  env_args: ["-arenas", "$arenas", "-stage", "rooftop", "-shaping", "0", "-pbrs", "0", "-wallCur", "0", "-goalObs", "0", "-mutualFall", "-0.5", "-selfplay", "0"]
engine_settings:
  no_graphics: true
  time_scale: $timescale
  target_frame_rate: -1
EOF
}

sample_stats() {
  local statfile=$1 delay=$2
  sleep "$delay"
  for i in 1 2 3 4 5; do
    local cpu_idle=$(LC_ALL=C vmstat 1 2 | tail -1 | awk '{print $15}')
    local gpu_u=$(nvidia-smi --query-gpu=utilization.gpu --format=csv,noheader,nounits 2>/dev/null | head -1)
    local mem_u=$(LC_ALL=C free -m | awk '/Mem:/{print $3}')
    echo "$((100-cpu_idle)) ${gpu_u:-0} ${mem_u:-0}" >> "$statfile"
  done
}

run_one() {
  local name=$1 num_envs=$2 arenas=$3 threaded=$4 timescale=$5 device=$6 port=$7
  kill_all; sleep 1
  local cfg="$OUT/cfg_${name}.yaml"
  local log="$OUT/log_${name}.txt"
  local sf="$OUT/stat_${name}.txt"
  rm -f "$sf"
  make_cfg "$cfg" "$num_envs" "$arenas" "$threaded" "$timescale"
  sample_stats "$sf" 10 &
  local spid=$!
  if [ "$device" = "cpu" ]; then
    timeout 180 env CUDA_VISIBLE_DEVICES="" "$MLAGENTS" "$cfg" --run-id="bench_${name}" --seed=1 --results-dir="$OUT" \
      --torch-device=cpu --base-port="$port" --force > "$log" 2>&1 || true
  else
    timeout 180 "$MLAGENTS" "$cfg" --run-id="bench_${name}" --seed=1 --results-dir="$OUT" \
      --torch-device=cuda --base-port="$port" --force > "$log" 2>&1 || true
  fi
  wait $spid 2>/dev/null || true
  kill_all
  local t20=$(grep "Step: 20000\." "$log" | head -1 | sed -n 's/.*Time Elapsed: \([0-9.]*\) s.*/\1/p')
  local t120=$(grep "Step: 120000\." "$log" | head -1 | sed -n 's/.*Time Elapsed: \([0-9.]*\) s.*/\1/p')
  local sps=$(awk -v a="$t20" -v b="$t120" 'BEGIN{if(b>a) printf "%.0f", 100000/(b-a); else print 0}')
  local min1m=$(awk -v s="$sps" 'BEGIN{if(s>0) printf "%.1f", 1000000/s/60; else print 999}')
  local stats=$(awk '{c+=$1;g+=$2;if($3>m)m=$3;n++}END{if(n>0) printf "%3.0f%% %2.0f%% %4.1fG", c/n, g/n, m/1024; else print "  0%  0%  0.0G"}' "$sf" 2>/dev/null || echo "  0%  0%  0.0G")
  printf "%-20s | env=%2d x ar=%2d (%3d) | thr=%-5s ts=%2d dev=%-4s | SPS=%5s | 1M=%4sm | CPU/GPU/RAM=%s\n" \
    "$name" "$num_envs" "$arenas" $((num_envs*arenas)) "$threaded" "$timescale" "$device" "$sps" "$min1m" "$stats"
}

run_parallel() {
  local name=$1 nruns=$2 num_envs=$3 arenas=$4 threaded=$5 timescale=$6 device=$7 baseport=$8
  kill_all; sleep 1
  local cfg="$OUT/cfg_${name}.yaml"
  local sf="$OUT/stat_${name}.txt"
  rm -f "$sf"
  make_cfg "$cfg" "$num_envs" "$arenas" "$threaded" "$timescale"
  sample_stats "$sf" 15 &
  local spid=$!
  local pids=()
  for k in $(seq 0 $((nruns-1))); do
    if [ "$device" = "cpu" ]; then
      timeout 240 env CUDA_VISIBLE_DEVICES="" "$MLAGENTS" "$cfg" --run-id="bench_${name}_${k}" --seed=$((k+1)) --results-dir="$OUT" \
        --torch-device=cpu --base-port=$((baseport + k*20)) --force > "$OUT/log_${name}_${k}.txt" 2>&1 &
    else
      timeout 240 "$MLAGENTS" "$cfg" --run-id="bench_${name}_${k}" --seed=$((k+1)) --results-dir="$OUT" \
        --torch-device=cuda --base-port=$((baseport + k*20)) --force > "$OUT/log_${name}_${k}.txt" 2>&1 &
    fi
    pids+=($!)
  done
  for p in "${pids[@]}"; do wait "$p" || true; done
  wait $spid 2>/dev/null || true
  kill_all
  local total_sps=0
  for k in $(seq 0 $((nruns-1))); do
    local log="$OUT/log_${name}_${k}.txt"
    local t20=$(grep "Step: 20000\." "$log" | head -1 | sed -n 's/.*Time Elapsed: \([0-9.]*\) s.*/\1/p')
    local t120=$(grep "Step: 120000\." "$log" | head -1 | sed -n 's/.*Time Elapsed: \([0-9.]*\) s.*/\1/p')
    local sps=$(awk -v a="$t20" -v b="$t120" 'BEGIN{if(b>a) printf "%.0f", 100000/(b-a); else print 0}')
    total_sps=$((total_sps + sps))
  done
  local min4m=$(awk -v s="$total_sps" 'BEGIN{if(s>0) printf "%.1f", 4000000/s/60; else print 999}')
  local stats=$(awk '{c+=$1;g+=$2;if($3>m)m=$3;n++}END{if(n>0) printf "%3.0f%% %2.0f%% %4.1fG", c/n, g/n, m/1024; else print "  0%  0%  0.0G"}' "$sf" 2>/dev/null || echo "  0%  0%  0.0G")
  printf "%-20s | %dx(%2dx%2d=%3d) | thr=%-5s ts=%2d dev=%-4s | TOT=%5s | 4x1M=%4sm | CPU/GPU/RAM=%s\n" \
    "$name" "$nruns" "$num_envs" "$arenas" $((num_envs*arenas)) "$threaded" "$timescale" "$device" "$total_sps" "$min4m" "$stats"
}

echo "=== SINGLE-RUN BENCHMARKS (100k pure window) ==="
run_one "base_8x10_cuda"       8  10 false 20 cuda 5100
run_one "base_8x10_cpu"        8  10 false 20 cpu  5120
run_one "base_8x10_thr_cpu"    8  10 true  20 cpu  5140
run_one "wide_8x30_cuda"       8  30 false 20 cuda 5160
run_one "wide_8x30_cpu"        8  30 true  20 cpu  5180
run_one "wide_8x40_cuda"       8  40 false 40 cuda 5200
run_one "wide_12x30_cuda"     12  30 false 40 cuda 5220

echo "=== MULTI-RUN PARALLEL BENCHMARKS (CPU 100% SATURATION) ==="
run_parallel "par2_6x25_cuda"  2  6 25 false 30 cuda 5260
run_parallel "par3_4x25_cuda"  3  4 25 false 30 cuda 5320
run_parallel "par4_3x25_cuda"  4  3 25 false 30 cuda 5400
echo "BENCH_ALL_DONE"
