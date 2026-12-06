#!/usr/bin/env python3
"""
Custom PyTorch PPO runner for ProtoFighter (Unity ML-Agents Environment).
Supports interchangeable deep sequence backbones with exact episode-boundary (done) state reset:
  - mlp        : 2-layer 256 MLP (baseline parity)
  - deep_lstm  : 3-layer Residual LayerNorm-LSTM (AlphaStar style)
  - deep_mamba : 4-layer Residual Selective SSM / Mamba (official MambaMixer math + RL done reset)

Connects directly to ProtoTrain.x86_64 via multiprocessing UnityEnvironment workers,
supports wall_scale curriculum via EnvironmentParametersChannel, and logs TensorBoard scalars.
"""
import argparse, math, os, time, multiprocessing as mp
import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F
from torch.distributions import Categorical
from torch.utils.tensorboard import SummaryWriter

ACTION_BRANCHES_BASE = [9, 2, 3, 3, 3, 2]
ACTION_BRANCHES_MOVES = [9, 2, 3, 3, 3, 2, 2, 2, 2]  # + jump, kick, headbutt
ACTION_BRANCHES = ACTION_BRANCHES_BASE
OBS_DIM = 49


# ───────────────────────── Normalization ─────────────────────────

class RunningMeanStd:
    def __init__(self, shape, eps=1e-4):
        self.mean = np.zeros(shape, dtype=np.float64)
        self.var = np.ones(shape, dtype=np.float64)
        self.count = eps

    def update(self, x: np.ndarray):
        if x.size == 0:
            return
        batch_mean = np.mean(x, axis=0)
        batch_var = np.var(x, axis=0)
        batch_count = x.shape[0]
        delta = batch_mean - self.mean
        tot = self.count + batch_count
        new_mean = self.mean + delta * batch_count / tot
        m_a = self.var * self.count
        m_b = batch_var * batch_count
        m2 = m_a + m_b + np.square(delta) * self.count * batch_count / tot
        self.mean = new_mean
        self.var = m2 / tot
        self.count = tot

    def normalize(self, x: np.ndarray) -> np.ndarray:
        return np.clip((x - self.mean) / np.sqrt(self.var + 1e-8), -5.0, 5.0).astype(np.float32)

    def state_dict(self):
        return {"mean": self.mean, "var": self.var, "count": self.count}

    def load_state_dict(self, d):
        self.mean, self.var, self.count = d["mean"], d["var"], d["count"]


# ───────────────────────── Backbones ─────────────────────────

def ortho_init(layer, gain=math.sqrt(2.0)):
    nn.init.orthogonal_(layer.weight, gain=gain)
    if layer.bias is not None:
        nn.init.zeros_(layer.bias)
    return layer


class RMSNorm(nn.Module):
    def __init__(self, d, eps=1e-5):
        super().__init__()
        self.eps = eps
        self.weight = nn.Parameter(torch.ones(d))

    def forward(self, x):
        return x * torch.rsqrt(x.pow(2).mean(-1, keepdim=True) + self.eps) * self.weight


# ───────────────────────── Non-Temporal Tabular Backbones ─────────────────────────

def sparsemax(logits: torch.Tensor, dim: int = -1) -> torch.Tensor:
    """Exact differentiable Sparsemax (Martins & Astudillo, 2016) used in TabNet."""
    z = logits - logits.max(dim=dim, keepdim=True).values
    z_sorted, _ = torch.sort(z, dim=dim, descending=True)
    k = torch.arange(1, z.size(dim) + 1, device=z.device, dtype=z.dtype)
    view_shape = [1] * z.ndim
    view_shape[dim] = -1
    k = k.view(*view_shape)
    cumsum = torch.cumsum(z_sorted, dim=dim)
    support = (1.0 + k * z_sorted) > cumsum
    k_z = support.sum(dim=dim, keepdim=True).clamp_min(1)
    tau = (cumsum.gather(dim, k_z - 1) - 1.0) / k_z.to(z.dtype)
    return torch.clamp(z - tau, min=0.0)


class _StatelessBackbone(nn.Module):
    is_recurrent = False

    def init_state(self, batch, device):
        return torch.zeros(batch, 1, device=device)

    def reset_state(self, state, mask):
        return state

    def forward_flat(self, x):
        raise NotImplementedError

    def forward_step(self, x, state):
        return self.forward_flat(x), state

    def forward_seq(self, x, dones, init_state):
        B, T, D = x.shape
        return self.forward_flat(x.reshape(B * T, D)).reshape(B, T, self.d_model)


class MLPBackbone(_StatelessBackbone):
    def __init__(self, obs_dim, d_model=256):
        super().__init__()
        self.d_model = d_model
        self.net = nn.Sequential(
            ortho_init(nn.Linear(obs_dim, d_model)), nn.SiLU(),
            ortho_init(nn.Linear(d_model, d_model)), nn.SiLU(),
        )

    def forward_flat(self, x):
        return self.net(x)


class SwiGLUBlock(nn.Module):
    def __init__(self, d_model, d_ff, resid_scale=1.0):
        super().__init__()
        self.norm = RMSNorm(d_model)
        self.w_gate_up = ortho_init(nn.Linear(d_model, d_ff * 2))
        self.w_down = ortho_init(nn.Linear(d_ff, d_model), gain=resid_scale)

    def forward(self, x):
        h = self.w_gate_up(self.norm(x))
        g, u = h.chunk(2, dim=-1)
        return x + self.w_down(F.silu(g) * u)


class BroResNetBackbone(_StatelessBackbone):
    """Deep Tabular ResNet / BroNet-SimBa style: Pre-RMSNorm Residual SwiGLU MLP."""
    def __init__(self, obs_dim, d_model=256, num_blocks=3, d_ff=256):
        super().__init__()
        self.d_model = d_model
        self.in_proj = nn.Sequential(
            ortho_init(nn.Linear(obs_dim, d_model)),
            RMSNorm(d_model),
            nn.SiLU(),
        )
        rscale = 1.0 / math.sqrt(2.0 * num_blocks)
        self.blocks = nn.ModuleList([SwiGLUBlock(d_model, d_ff, resid_scale=rscale) for _ in range(num_blocks)])
        self.final_norm = RMSNorm(d_model)

    def forward_flat(self, x):
        h = self.in_proj(x)
        for blk in self.blocks:
            h = blk(h)
        return self.final_norm(h)


class _MHSAEncoderBlock(nn.Module):
    def __init__(self, d_tok, n_heads, d_ff, ffn_type="swiglu", resid_scale=1.0):
        super().__init__()
        self.d_tok = d_tok
        self.n_heads = n_heads
        self.d_head = d_tok // n_heads
        self.norm1 = nn.LayerNorm(d_tok)
        self.qkv = ortho_init(nn.Linear(d_tok, 3 * d_tok, bias=False))
        self.o_proj = ortho_init(nn.Linear(d_tok, d_tok, bias=False), gain=resid_scale)
        self.norm2 = nn.LayerNorm(d_tok)
        self.ffn_type = ffn_type
        self.w_gate_up = ortho_init(nn.Linear(d_tok, 2 * d_ff))
        self.w_down = ortho_init(nn.Linear(d_ff, d_tok), gain=resid_scale)

    def forward(self, x):
        B, T, D = x.shape
        qkv = self.qkv(self.norm1(x)).view(B, T, 3, self.n_heads, self.d_head)
        q, k, v = qkv.unbind(dim=2)
        q, k, v = q.transpose(1, 2), k.transpose(1, 2), v.transpose(1, 2)
        attn = F.scaled_dot_product_attention(q, k, v)
        attn = attn.transpose(1, 2).contiguous().view(B, T, D)
        x = x + self.o_proj(attn)
        h = self.w_gate_up(self.norm2(x))
        g, u = h.chunk(2, dim=-1)
        act = F.gelu(g) if self.ffn_type == "geglu" else F.silu(g)
        return x + self.w_down(act * u)


class FTTransformerBackbone(_StatelessBackbone):
    """FT-Transformer (Gorishniy et al., NeurIPS 2021): Feature Tokenizer + [CLS] + Pre-LN Transformer."""
    def __init__(self, obs_dim, d_model=256, d_tok=128, num_layers=3, n_heads=4, d_ff=256):
        super().__init__()
        self.obs_dim = obs_dim
        self.d_model = d_model
        self.d_tok = d_tok
        self.feat_w = nn.Parameter(torch.empty(obs_dim, d_tok))
        self.feat_b = nn.Parameter(torch.zeros(obs_dim, d_tok))
        self.cls_tok = nn.Parameter(torch.zeros(1, 1, d_tok))
        nn.init.normal_(self.feat_w, std=1.0 / math.sqrt(d_tok))
        nn.init.normal_(self.cls_tok, std=0.02)
        rscale = 1.0 / math.sqrt(2.0 * num_layers)
        self.layers = nn.ModuleList([
            _MHSAEncoderBlock(d_tok, n_heads, d_ff, ffn_type="swiglu", resid_scale=rscale)
            for _ in range(num_layers)
        ])
        self.head = nn.Sequential(
            nn.LayerNorm(d_tok),
            ortho_init(nn.Linear(d_tok, d_model)),
            nn.SiLU(),
        )

    def forward_flat(self, x):
        B = x.shape[0]
        tokens = x.unsqueeze(-1) * self.feat_w.unsqueeze(0) + self.feat_b.unsqueeze(0)
        cls = self.cls_tok.expand(B, -1, -1)
        h = torch.cat([cls, tokens], dim=1)  # [B, obs_dim+1, d_tok]
        for layer in self.layers:
            h = layer(h)
        return self.head(h[:, 0])


class _TabNetGLUBlock(nn.Module):
    def __init__(self, in_dim, out_dim):
        super().__init__()
        self.fc = ortho_init(nn.Linear(in_dim, out_dim * 2))
        self.norm = nn.LayerNorm(out_dim * 2)

    def forward(self, x):
        h = self.norm(self.fc(x))
        a, b = h.chunk(2, dim=-1)
        return a * torch.sigmoid(b)


class TabNetBackbone(_StatelessBackbone):
    """TabNet (Arik & Pfister, AAAI 2021) adapted with LayerNorm for exact RL batch=1 equivalence."""
    def __init__(self, obs_dim, d_model=256, n_steps=4, n_d=128, n_a=128, gamma=1.5):
        super().__init__()
        self.obs_dim = obs_dim
        self.d_model = d_model
        self.n_steps = n_steps
        self.n_d = n_d
        self.n_a = n_a
        self.gamma = gamma
        dim_da = n_d + n_a
        self.in_norm = nn.LayerNorm(obs_dim)
        # Shared feature transformer (2 GLU layers)
        self.shared_0 = _TabNetGLUBlock(obs_dim, dim_da)
        self.shared_1 = _TabNetGLUBlock(dim_da, dim_da)
        # Step-specific feature transformers (2 GLU layers each) & attentive masks
        self.step_glu0 = nn.ModuleList([_TabNetGLUBlock(dim_da, dim_da) for _ in range(n_steps + 1)])
        self.step_glu1 = nn.ModuleList([_TabNetGLUBlock(dim_da, dim_da) for _ in range(n_steps + 1)])
        self.attn_fc = nn.ModuleList([
            nn.Sequential(ortho_init(nn.Linear(n_a, obs_dim)), nn.LayerNorm(obs_dim))
            for _ in range(n_steps)
        ])
        self.out_proj = nn.Sequential(
            nn.LayerNorm(n_d),
            ortho_init(nn.Linear(n_d, d_model)),
            nn.SiLU(),
        )
        self.scale = math.sqrt(0.5)

    def _feat_transform(self, x, step_idx):
        h = self.shared_0(x)
        h = (self.shared_1(h) + h) * self.scale
        h = (self.step_glu0[step_idx](h) + h) * self.scale
        h = (self.step_glu1[step_idx](h) + h) * self.scale
        return h

    def forward_flat(self, x):
        B = x.shape[0]
        x_n = self.in_norm(x)
        prior = torch.ones(B, self.obs_dim, device=x.device, dtype=x.dtype)
        h0 = self._feat_transform(x_n, 0)
        att_in = h0[:, self.n_d:]
        agg = torch.zeros(B, self.n_d, device=x.device, dtype=x.dtype)
        for s in range(self.n_steps):
            mask_logits = self.attn_fc[s](att_in) * prior
            mask = sparsemax(mask_logits, dim=-1)
            prior = prior * (self.gamma - mask)
            masked_x = mask * x_n
            hs = self._feat_transform(masked_x, s + 1)
            agg = agg + F.relu(hs[:, :self.n_d])
            att_in = hs[:, self.n_d:]
        return self.out_proj(agg)


class SAINTBackbone(_StatelessBackbone):
    """SAINT-s (Somepalli et al., 2021): Per-Feature MLP Tokenizer + MHSA + GEGLU + Full-Feature Readout."""
    def __init__(self, obs_dim, d_model=256, d_tok=48, feat_hid=16, num_layers=3, n_heads=4, d_ff=96):
        super().__init__()
        self.obs_dim = obs_dim
        self.d_model = d_model
        self.d_tok = d_tok
        # Parallel per-feature 2-layer MLP: x_j (scalar) -> feat_hid -> d_tok
        self.tok_w1 = nn.Parameter(torch.empty(obs_dim, feat_hid))
        self.tok_b1 = nn.Parameter(torch.zeros(obs_dim, feat_hid))
        self.tok_w2 = nn.Parameter(torch.empty(obs_dim, feat_hid, d_tok))
        self.tok_b2 = nn.Parameter(torch.zeros(obs_dim, d_tok))
        nn.init.normal_(self.tok_w1, std=1.0 / math.sqrt(feat_hid))
        nn.init.normal_(self.tok_w2, std=1.0 / math.sqrt(feat_hid))
        self.pos_emb = nn.Parameter(torch.zeros(1, obs_dim, d_tok))
        nn.init.normal_(self.pos_emb, std=0.02)
        rscale = 1.0 / math.sqrt(2.0 * num_layers)
        self.layers = nn.ModuleList([
            _MHSAEncoderBlock(d_tok, n_heads, d_ff, ffn_type="geglu", resid_scale=rscale)
            for _ in range(num_layers)
        ])
        self.norm_out = nn.LayerNorm(d_tok)
        self.readout = nn.Sequential(
            ortho_init(nn.Linear(obs_dim * d_tok, d_model)),
            nn.LayerNorm(d_model),
            nn.GELU(),
        )

    def forward_flat(self, x):
        # x: [B, F] -> [B, F, feat_hid] -> [B, F, d_tok]
        h = F.relu(x.unsqueeze(-1) * self.tok_w1.unsqueeze(0) + self.tok_b1.unsqueeze(0))
        h = torch.einsum("bfh,fhd->bfd", h, self.tok_w2) + self.tok_b2.unsqueeze(0) + self.pos_emb
        for layer in self.layers:
            h = layer(h)
        h = self.norm_out(h).reshape(x.shape[0], self.obs_dim * self.d_tok)
        return self.readout(h)


class DeepResidualLNLSTM(nn.Module):
    """3-layer Residual LayerNorm-LSTM (AlphaStar-style deep recurrent policy)."""
    is_recurrent = True

    def __init__(self, obs_dim, d_model=256, num_layers=3):
        super().__init__()
        self.d_model = d_model
        self.num_layers = num_layers
        self.in_proj = nn.Sequential(
            ortho_init(nn.Linear(obs_dim, d_model)),
            nn.LayerNorm(d_model),
            nn.SiLU(),
        )
        self.cells = nn.ModuleList([nn.LSTMCell(d_model, d_model) for _ in range(num_layers)])
        self.norms = nn.ModuleList([nn.LayerNorm(d_model) for _ in range(num_layers)])
        for cell in self.cells:
            for name, p in cell.named_parameters():
                if "weight" in name:
                    nn.init.orthogonal_(p, gain=1.0)
                elif "bias" in name:
                    nn.init.zeros_(p)

    def init_state(self, batch, device):
        # Packed tensor: [batch, num_layers, 2, d_model] (h and c)
        return torch.zeros(batch, self.num_layers, 2, self.d_model, device=device)

    def reset_state(self, state, done_mask):
        # done_mask: [batch] bool or float (1 = reset)
        keep = (1.0 - done_mask.float()).view(-1, 1, 1, 1)
        return state * keep

    def forward_step(self, x, state):
        # x: [B, obs_dim], state: [B, L, 2, D]
        z = self.in_proj(x)
        new_states = []
        for l in range(self.num_layers):
            h_prev = state[:, l, 0]
            c_prev = state[:, l, 1]
            h, c = self.cells[l](z, (h_prev, c_prev))
            z = z + self.norms[l](h)
            new_states.append(torch.stack([h, c], dim=1))
        return z, torch.stack(new_states, dim=1)

    def forward_seq(self, x, dones, init_state):
        # x: [B, T, obs_dim], dones: [B, T] (1 if episode started fresh at step t)
        B, T, _ = x.shape
        z_seq = self.in_proj(x)
        state = init_state
        outs = []
        for t in range(T):
            keep = (1.0 - dones[:, t]).view(B, 1, 1, 1)
            state = state * keep
            z = z_seq[:, t]
            new_states = []
            for l in range(self.num_layers):
                h, c = self.cells[l](z, (state[:, l, 0], state[:, l, 1]))
                z = z + self.norms[l](h)
                new_states.append(torch.stack([h, c], dim=1))
            state = torch.stack(new_states, dim=1)
            outs.append(z)
        return torch.stack(outs, dim=1)


class MambaBlock(nn.Module):
    """Selective SSM (Mamba) block with exact step-by-step & sequence state/conv reset."""
    def __init__(self, d_model=256, d_state=16, d_conv=4, expand=2):
        super().__init__()
        self.d_model = d_model
        self.d_state = d_state
        self.d_conv = d_conv
        self.d_inner = d_model * expand
        self.dt_rank = max(16, math.ceil(d_model / 16))

        self.norm = RMSNorm(d_model)
        self.in_proj = nn.Linear(d_model, self.d_inner * 2, bias=False)
        # Depthwise causal conv weights: [d_inner, d_conv]
        self.conv_weight = nn.Parameter(torch.empty(self.d_inner, d_conv))
        self.conv_bias = nn.Parameter(torch.zeros(self.d_inner))
        nn.init.uniform_(self.conv_weight, -1.0 / math.sqrt(d_conv), 1.0 / math.sqrt(d_conv))

        self.x_proj = nn.Linear(self.d_inner, self.dt_rank + 2 * d_state, bias=False)
        self.dt_proj = nn.Linear(self.dt_rank, self.d_inner, bias=True)
        # Initialize dt_proj bias so softplus(bias) in [0.001, 0.1]
        dt = torch.exp(torch.rand(self.d_inner) * (math.log(0.1) - math.log(0.001)) + math.log(0.001))
        inv_dt = dt + torch.log(-torch.expm1(-dt))
        with torch.no_grad():
            self.dt_proj.bias.copy_(inv_dt)

        A = torch.arange(1, d_state + 1, dtype=torch.float32).unsqueeze(0).repeat(self.d_inner, 1)
        self.A_log = nn.Parameter(torch.log(A))
        self.D = nn.Parameter(torch.ones(self.d_inner))
        self.out_proj = nn.Linear(self.d_inner, d_model, bias=False)

    def step(self, x_in, ssm_h, conv_buf):
        # x_in: [B, d_model], ssm_h: [B, d_inner, d_state], conv_buf: [B, d_inner, d_conv-1]
        xz = self.in_proj(self.norm(x_in))
        x, z = xz.chunk(2, dim=-1)  # [B, d_inner]

        # Causal depthwise 1D conv
        conv_win = torch.cat([conv_buf, x.unsqueeze(-1)], dim=-1)  # [B, d_inner, d_conv]
        new_conv_buf = conv_win[:, :, 1:]
        x_conv = F.silu((conv_win * self.conv_weight.unsqueeze(0)).sum(dim=-1) + self.conv_bias)

        # Selective SSM parameters (dt, B, C)
        x_dbc = self.x_proj(x_conv)
        dt_raw, B_p, C_p = torch.split(x_dbc, [self.dt_rank, self.d_state, self.d_state], dim=-1)
        dt = F.softplus(self.dt_proj(dt_raw))  # [B, d_inner]
        A = -torch.exp(self.A_log)             # [d_inner, d_state]

        dA = torch.exp(dt.unsqueeze(-1) * A.unsqueeze(0))                 # [B, d_inner, d_state]
        dBx = (dt * x_conv).unsqueeze(-1) * B_p.unsqueeze(1)              # [B, d_inner, d_state]
        new_h = dA * ssm_h + dBx
        y = (new_h * C_p.unsqueeze(1)).sum(dim=-1) + self.D * x_conv      # [B, d_inner]
        y = y * F.silu(z)
        return x_in + self.out_proj(y), new_h, new_conv_buf


class DeepMambaBackbone(nn.Module):
    """4-layer Residual Selective SSM (Mamba) with exact per-slot episode done reset."""
    is_recurrent = True

    def __init__(self, obs_dim, d_model=256, num_layers=4, d_state=16, d_conv=4, expand=2):
        super().__init__()
        self.d_model = d_model
        self.num_layers = num_layers
        self.d_inner = d_model * expand
        self.d_state = d_state
        self.d_conv = d_conv
        self.in_proj = nn.Sequential(ortho_init(nn.Linear(obs_dim, d_model)), RMSNorm(d_model))
        self.blocks = nn.ModuleList([MambaBlock(d_model, d_state, d_conv, expand) for _ in range(num_layers)])
        # Residual output projection scaling per Mamba paper (1 / sqrt(2 * L))
        for blk in self.blocks:
            nn.init.normal_(blk.out_proj.weight, std=0.02 / math.sqrt(2.0 * num_layers))
        self.final_norm = RMSNorm(d_model)
        self.state_width = d_state + (d_conv - 1)  # pack ssm_h + conv_buf along last dim

    def init_state(self, batch, device):
        return torch.zeros(batch, self.num_layers, self.d_inner, self.state_width, device=device)

    def reset_state(self, state, done_mask):
        keep = (1.0 - done_mask.float()).view(-1, 1, 1, 1)
        return state * keep

    def forward_step(self, x, state):
        z = self.in_proj(x)
        new_states = []
        for l, blk in enumerate(self.blocks):
            ssm_h = state[:, l, :, :self.d_state]
            conv_buf = state[:, l, :, self.d_state:]
            z, nh, nc = blk.step(z, ssm_h, conv_buf)
            new_states.append(torch.cat([nh, nc], dim=-1))
        return self.final_norm(z), torch.stack(new_states, dim=1)

    def forward_seq(self, x, dones, init_state):
        B, T, _ = x.shape
        z_seq = self.in_proj(x)
        # Unpack per layer to avoid stack overhead per timestep
        hs = [init_state[:, l, :, :self.d_state] for l in range(self.num_layers)]
        cs = [init_state[:, l, :, self.d_state:] for l in range(self.num_layers)]
        outs = []
        for t in range(T):
            keep = (1.0 - dones[:, t]).view(B, 1, 1)
            z = z_seq[:, t]
            for l, blk in enumerate(self.blocks):
                hs[l] = hs[l] * keep
                cs[l] = cs[l] * keep
                z, hs[l], cs[l] = blk.step(z, hs[l], cs[l])
            outs.append(self.final_norm(z))
        return torch.stack(outs, dim=1)


ALL_BACKBONES = ["mlp", "bro_resnet", "ft_transformer", "tabnet", "saint", "deep_lstm", "deep_mamba"]


def make_backbone(backbone_name: str, obs_dim=OBS_DIM, d_model=256):
    if backbone_name == "mlp":
        return MLPBackbone(obs_dim, d_model)
    if backbone_name == "bro_resnet":
        return BroResNetBackbone(obs_dim, d_model, num_blocks=3, d_ff=256)
    if backbone_name == "ft_transformer":
        return FTTransformerBackbone(obs_dim, d_model, d_tok=96, num_layers=3, n_heads=4, d_ff=192)
    if backbone_name == "tabnet":
        return TabNetBackbone(obs_dim, d_model, n_steps=3, n_d=96, n_a=96, gamma=1.5)
    if backbone_name == "saint":
        return SAINTBackbone(obs_dim, d_model, d_tok=48, feat_hid=16, num_layers=3, n_heads=4, d_ff=96)
    if backbone_name == "deep_lstm":
        return DeepResidualLNLSTM(obs_dim, d_model, num_layers=3)
    if backbone_name == "deep_mamba":
        return DeepMambaBackbone(obs_dim, d_model, num_layers=4, d_state=16, d_conv=4, expand=2)
    raise ValueError(f"Unknown backbone: {backbone_name}")


class ProtoActorCritic(nn.Module):
    def __init__(self, backbone_name: str, obs_dim=OBS_DIM, d_model=256, separate_critic=False, action_branches=None, moves_init_bias=-2.5):
        super().__init__()
        self.backbone_name = backbone_name
        self.separate_critic = separate_critic
        self.action_branches = list(action_branches) if action_branches is not None else list(ACTION_BRANCHES_BASE)
        self.backbone = make_backbone(backbone_name, obs_dim, d_model)
        self.critic_backbone = make_backbone(backbone_name, obs_dim, d_model) if separate_critic else None
        self.is_recurrent = bool(getattr(self.backbone, "is_recurrent", False))
        self.actor = ortho_init(nn.Linear(d_model, sum(self.action_branches)), gain=0.01)
        if len(self.action_branches) > 6 and moves_init_bias != 0.0:
            with torch.no_grad():
                offset = sum(self.action_branches[:6])
                for b in self.action_branches[6:]:
                    self.actor.bias[offset + 1] = float(moves_init_bias)
                    offset += b
        self.critic = ortho_init(nn.Linear(d_model, 1), gain=1.0)

    def init_state(self, batch, device):
        a_st = self.backbone.init_state(batch, device)
        if not self.separate_critic:
            return a_st
        c_st = self.critic_backbone.init_state(batch, device)
        return torch.cat([a_st, c_st], dim=1)

    def reset_state(self, state, done_mask):
        if not self.separate_critic:
            return self.backbone.reset_state(state, done_mask)
        half = state.shape[1] // 2
        a_st = self.backbone.reset_state(state[:, :half], done_mask)
        c_st = self.critic_backbone.reset_state(state[:, half:], done_mask)
        return torch.cat([a_st, c_st], dim=1)

    def act_step(self, obs, state, deterministic=False):
        if not self.separate_critic:
            feat, next_state = self.backbone.forward_step(obs, state)
            c_feat = feat
        else:
            half = state.shape[1] // 2
            feat, a_next = self.backbone.forward_step(obs, state[:, :half])
            c_feat, c_next = self.critic_backbone.forward_step(obs, state[:, half:])
            next_state = torch.cat([a_next, c_next], dim=1)
        logits = self.actor(feat)
        value = self.critic(c_feat).squeeze(-1)
        splits = torch.split(logits, self.action_branches, dim=-1)
        acts, logps = [], []
        for sp in splits:
            dist = Categorical(logits=sp)
            a = dist.probs.argmax(dim=-1) if deterministic else dist.sample()
            acts.append(a)
            logps.append(dist.log_prob(a))
        return torch.stack(acts, dim=-1), torch.stack(logps, dim=-1).sum(dim=-1), value, next_state

    def evaluate_flat(self, obs, act):
        feat = self.backbone.forward_flat(obs)
        c_feat = self.critic_backbone.forward_flat(obs) if self.separate_critic else feat
        logits = self.actor(feat)
        values = self.critic(c_feat).squeeze(-1)
        splits = torch.split(logits, self.action_branches, dim=-1)
        logps, ents = [], []
        for k, sp in enumerate(splits):
            dist = Categorical(logits=sp)
            logps.append(dist.log_prob(act[..., k]))
            ents.append(dist.entropy())
        return torch.stack(logps, dim=-1).sum(dim=-1), torch.stack(ents, dim=-1).sum(dim=-1), values

    def evaluate_seq(self, obs_seq, act_seq, dones_seq, init_state):
        if not self.separate_critic:
            feat = self.backbone.forward_seq(obs_seq, dones_seq, init_state)
            c_feat = feat
        else:
            half = init_state.shape[1] // 2
            feat = self.backbone.forward_seq(obs_seq, dones_seq, init_state[:, :half])
            c_feat = self.critic_backbone.forward_seq(obs_seq, dones_seq, init_state[:, half:])
        logits = self.actor(feat)
        values = self.critic(c_feat).squeeze(-1)
        splits = torch.split(logits, self.action_branches, dim=-1)
        logps, ents = [], []
        for k, sp in enumerate(splits):
            dist = Categorical(logits=sp)
            logps.append(dist.log_prob(act_seq[..., k]))
            ents.append(dist.entropy())
        return torch.stack(logps, dim=-1).sum(dim=-1), torch.stack(ents, dim=-1).sum(dim=-1), values


# ───────────────────────── Multiprocessing Unity Worker ─────────────────────────

def unity_worker(conn, env_path, port, seed, extra_args, time_scale):
    from mlagents_envs.environment import UnityEnvironment
    from mlagents_envs.base_env import ActionTuple
    from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel
    from mlagents_envs.side_channel.environment_parameters_channel import EnvironmentParametersChannel
    from mlagents_envs.side_channel.stats_side_channel import StatsSideChannel

    eng_ch = EngineConfigurationChannel()
    param_ch = EnvironmentParametersChannel()
    stats_ch = StatsSideChannel()
    env = UnityEnvironment(
        file_name=env_path,
        base_port=port,
        seed=seed,
        no_graphics=True,
        side_channels=[eng_ch, param_ch, stats_ch],
        additional_args=extra_args,
    )
    eng_ch.set_configuration_parameters(time_scale=float(time_scale), target_frame_rate=-1)
    param_ch.set_float_parameter("wall_scale", 0.0)
    env.reset()
    bname = list(env.behavior_specs.keys())[0]

    def read_step():
        dec, term = env.get_steps(bname)
        st = stats_ch.get_and_reset_stats()
        return (
            dec.agent_id.copy(),
            dec.obs[0].astype(np.float32) if len(dec) > 0 else np.zeros((0, OBS_DIM), dtype=np.float32),
            dec.reward.astype(np.float32) if len(dec) > 0 else np.zeros((0,), dtype=np.float32),
            term.agent_id.copy(),
            term.reward.astype(np.float32) if len(term) > 0 else np.zeros((0,), dtype=np.float32),
            st,
        )

    conn.send(("ready", read_step()))
    try:
        while True:
            cmd, payload = conn.recv()
            if cmd == "step":
                acts = payload
                if acts is not None and len(acts) > 0:
                    env.set_actions(bname, ActionTuple(discrete=acts.astype(np.int32)))
                env.step()
                conn.send(("step", read_step()))
            elif cmd == "set_param":
                k, v = payload
                param_ch.set_float_parameter(k, float(v))
                conn.send(("ok", None))
            elif cmd == "close":
                break
    finally:
        env.close()
        conn.close()


# ───────────────────────── Self-Test (Train/Infer Equivalence) ─────────────────────────

def verify_backbones(device):
    prev_prec = torch.get_float32_matmul_precision()
    torch.set_float32_matmul_precision("highest")
    for sep in [True]:
        for name in ALL_BACKBONES:
            m = ProtoActorCritic(name, separate_critic=sep).to(device)
            m.eval()
            B, T = 4, 16
            x = torch.randn(B, T, OBS_DIM, device=device)
            dones = torch.zeros(B, T, device=device)
            dones[0, 5] = 1.0
            dones[2, 11] = 1.0
            st0 = m.init_state(B, device)
            acts = torch.zeros(B, T, len(ACTION_BRANCHES), dtype=torch.long, device=device)
            with torch.no_grad():
                seq_lp, _, seq_v = m.evaluate_seq(x, acts, dones, st0)
                st = st0.clone()
                step_vs = []
                for t in range(T):
                    st = m.reset_state(st, dones[:, t])
                    _, _, v, st = m.act_step(x[:, t], st, deterministic=True)
                    step_vs.append(v)
                step_v = torch.stack(step_vs, dim=1)
                if not m.is_recurrent:
                    _, _, flat_v = m.evaluate_flat(x.reshape(B * T, OBS_DIM), acts.reshape(B * T, -1))
                    flat_err = (flat_v.reshape(B, T) - step_v).abs().max().item()
                else:
                    flat_err = 0.0
            err = max((seq_v - step_v).abs().max().item(), flat_err)
            n_params = sum(p.numel() for p in m.parameters())
            mode = "seq-BPTT" if m.is_recurrent else "flat-IID"
            print(f"[Verify] {name:14s} ({mode}) sep={int(sep)}: params={n_params/1e6:.2f}M ({n_params*4/1e6:.1f}MB) max_v_err={err:.2e}")
            assert err < 1e-3, f"Mismatch in {name} sep={sep}: {err}"
    torch.set_float32_matmul_precision(prev_prec)


# ───────────────────────── Main PPO Training Loop ─────────────────────────

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run-id", required=True)
    ap.add_argument("--backbone", choices=ALL_BACKBONES, required=True)
    ap.add_argument("--env-path", default=os.path.expanduser("~/remote/rf-proto/env/ProtoTrain.x86_64"))
    ap.add_argument("--results-dir", default=os.path.expanduser("~/remote/rf-proto/ml_results"))
    ap.add_argument("--num-envs", type=int, default=3)
    ap.add_argument("--arenas", type=int, default=25)
    ap.add_argument("--time-scale", type=int, default=30)
    ap.add_argument("--base-port", type=int, default=5140)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--wallCur", type=int, default=1)
    ap.add_argument("--goalObs", type=int, default=0)
    ap.add_argument("--pbrs", type=int, default=0)
    ap.add_argument("--moves", type=int, default=0, help="1: enable jump/kick/headbutt (9 discrete branches)")
    ap.add_argument("--moves-init-bias", type=float, default=-2.5,
                    help="Initial logit bias for jump/kick/headbutt ON action (prevents 50%x20Hz self-KO spam)")
    ap.add_argument("--max-steps", type=int, default=1000000)
    ap.add_argument("--buffer-size", type=int, default=20480)
    ap.add_argument("--batch-size", type=int, default=2048)
    ap.add_argument("--seq-len", type=int, default=32)
    ap.add_argument("--num-epochs", type=int, default=3)
    ap.add_argument("--lr", type=float, default=3e-4)
    ap.add_argument("--beta", type=float, default=1.5e-3)
    ap.add_argument("--gamma", type=float, default=0.995)
    ap.add_argument("--gae-lambda", type=float, default=0.95)
    ap.add_argument("--clip-eps", type=float, default=0.2)
    ap.add_argument("--d-model", type=int, default=256)
    ap.add_argument("--separate-critic", type=int, default=1)
    ap.add_argument("--beta-schedule", choices=["linear", "constant"], default="linear")
    ap.add_argument("--wall-mode", choices=["step", "win"], default="step",
                    help="step: 0->0.5->1.0 at 25%/55%; win: continuous Win [0, win_wall_max] -> wall [0, 1]")
    ap.add_argument("--win-wall-max", type=float, default=0.50,
                    help="Win rate mapped to wall_scale=1.0 when --wall-mode=win")
    ap.add_argument("--win-ema-alpha", type=float, default=0.25)
    ap.add_argument("--summary-freq", type=int, default=20000)
    ap.add_argument("--save-every", type=int, default=0,
                    help="Save periodic checkpoints every N steps (0=only final)")
    ap.add_argument("--verify-only", action="store_true")
    args = ap.parse_args()

    torch.set_float32_matmul_precision("high")
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    torch.manual_seed(args.seed)
    np.random.seed(args.seed)

    if args.verify_only:
        verify_backbones(device)
        return

    run_dir = os.path.join(args.results_dir, args.run_id, "ProtoFighter")
    os.makedirs(run_dir, exist_ok=True)
    writer = SummaryWriter(log_dir=run_dir)

    action_branches = ACTION_BRANCHES_MOVES if args.moves else ACTION_BRANCHES_BASE
    model = ProtoActorCritic(
        args.backbone, OBS_DIM, args.d_model,
        separate_critic=bool(args.separate_critic),
        action_branches=action_branches,
        moves_init_bias=args.moves_init_bias,
    ).to(device)
    n_params = sum(p.numel() for p in model.parameters())
    upd_mode = "seq-BPTT" if model.is_recurrent else "flat-IID"
    print(f"[CustomPPO] run={args.run_id} backbone={args.backbone} ({upd_mode}) sepCritic={args.separate_critic} wallMode={args.wall_mode} betaSched={args.beta_schedule} params={n_params/1e6:.2f}M ({n_params*4/1e6:.1f}MB) wallCur={args.wallCur} goalObs={args.goalObs} pbrs={args.pbrs} moves={args.moves} device={device}", flush=True)
    optimizer = torch.optim.Adam(model.parameters(), lr=args.lr, eps=1e-5)
    obs_rms = RunningMeanStd((OBS_DIM,))

    extra_args = [
        "-arenas", str(args.arenas), "-stage", "rooftop",
        "-shaping", "0", "-pbrs", str(args.pbrs),
        "-wallCur", str(args.wallCur), "-goalObs", str(args.goalObs),
        "-moves", str(args.moves),
        "-mutualFall", "-0.5", "-selfplay", "0",
    ]

    ctx = mp.get_context("spawn")
    conns, procs = [], []
    for w in range(args.num_envs):
        parent_c, child_c = ctx.Pipe()
        p = ctx.Process(
            target=unity_worker,
            args=(child_c, args.env_path, args.base_port + w, args.seed * 100 + w, extra_args, args.time_scale),
            daemon=True,
        )
        p.start()
        conns.append(parent_c)
        procs.append(p)

    # Initial ready state
    latest = [None] * args.num_envs
    for w, c in enumerate(conns):
        tag, data = c.recv()
        assert tag == "ready"
        latest[w] = data

    # Set initial wall_scale
    cur_wall = 0.0 if args.wallCur else 1.0
    for c in conns:
        c.send(("set_param", ("wall_scale", cur_wall)))
    for c in conns:
        c.recv()

    # Per-slot state & trajectory buffers (key = (worker, agent_id))
    slot_state = {}      # key -> tensor [1, ...] on device
    slot_prev = {}       # key -> dict(obs, act, logp, val, done_before, init_state_cpu)
    slot_traj = {}       # key -> list of completed transitions
    slot_done_next = {}  # key -> bool (was terminated before next decision)
    stats_accum = {}     # Unity StatsSideChannel metrics
    win_window = []      # recent episode win outcomes for win-mapped wall curriculum
    ema_win = 0.0
    ema_init = False

    global_steps = 0
    collected_transitions = 0
    next_summary = args.summary_freq
    next_save = args.save_every if args.save_every > 0 else 0
    t_start = time.time()
    last_log_t = t_start
    last_log_steps = 0

    def save_ckpt(path):
        torch.save({
            "backbone": args.backbone,
            "separate_critic": bool(args.separate_critic),
            "d_model": args.d_model,
            "goalObs": args.goalObs,
            "moves": bool(args.moves),
            "action_branches": action_branches,
            "model": model.state_dict(),
            "obs_rms": obs_rms.state_dict(),
            "steps": global_steps,
        }, path)

    def ensure_slot(key):
        if key not in slot_state:
            slot_state[key] = model.init_state(1, device)
            slot_traj[key] = []
            slot_done_next[key] = True

    def accumulate_stats(st_dict):
        for k, vals in st_dict.items():
            if k not in stats_accum:
                stats_accum[k] = []
            for v, _agg in vals:
                fv = float(v)
                stats_accum[k].append(fv)
                if k == "Proto/Win":
                    win_window.append(fv)

    def broadcast_wall(new_wall, log_change=True):
        nonlocal cur_wall
        cur_wall = float(np.clip(new_wall, 0.0, 1.0))
        for c in conns:
            c.send(("set_param", ("wall_scale", cur_wall)))
        for c in conns:
            c.recv()
        if log_change:
            print(f"[CustomPPO] Curriculum wall_scale -> {cur_wall:.3f} (ema_win={ema_win:.3f}) at step {global_steps}", flush=True)

    def flush_summary():
        nonlocal last_log_t, last_log_steps
        now = time.time()
        sps = (global_steps - last_log_steps) / max(1e-3, now - last_log_t)
        last_log_t, last_log_steps = now, global_steps
        writer.add_scalar("Perf/SPS", sps, global_steps)
        writer.add_scalar("Curriculum/WallScale", cur_wall, global_steps)
        if args.wall_mode == "win":
            writer.add_scalar("Curriculum/EmaWin", ema_win, global_steps)
        summary_parts = [f"Step: {global_steps}", f"Elapsed: {now - t_start:.1f}s", f"SPS: {sps:.0f}", f"Wall: {cur_wall:.2f}"]
        for k, vals in list(stats_accum.items()):
            if not vals:
                continue
            m = float(np.mean(vals))
            writer.add_scalar(k, m, global_steps)
            if k in ("Proto/Win", "Proto/Loss", "Proto/Timeout", "Proto/GripTime", "Proto/LiftTime"):
                summary_parts.append(f"{k.split('/')[1]}={m:.3f}")
        stats_accum.clear()
        print("[CustomPPO] " + " | ".join(summary_parts), flush=True)

    try:
        while global_steps < args.max_steps:
            # Update wall_scale curriculum
            if args.wallCur:
                if args.wall_mode == "step":
                    prog = global_steps / float(args.max_steps)
                    target_wall = 0.0 if prog < 0.25 else (0.5 if prog < 0.55 else 1.0)
                    if target_wall != cur_wall:
                        broadcast_wall(target_wall)
                elif args.wall_mode == "win" and len(win_window) >= 20:
                    batch_win = float(np.mean(win_window))
                    win_window.clear()
                    if not ema_init:
                        ema_win = batch_win
                        ema_init = True
                    else:
                        a = args.win_ema_alpha
                        ema_win = (1.0 - a) * ema_win + a * batch_win
                    target_wall = float(np.clip(ema_win / max(1e-4, args.win_wall_max), 0.0, 1.0))
                    if abs(target_wall - cur_wall) >= 0.015 or (target_wall in (0.0, 1.0) and target_wall != cur_wall):
                        broadcast_wall(round(target_wall, 3), log_change=False)

            # 1. Process terminal & decision steps across all workers
            batch_keys, batch_obs_raw, batch_states, batch_dones_before = [], [], [], []
            worker_dec_indices = [[] for _ in range(args.num_envs)]

            for w in range(args.num_envs):
                dec_ids, dec_obs, dec_rew, term_ids, term_rew, st = latest[w]
                accumulate_stats(st)

                # First finalize any terminated agents
                term_set = set()
                for idx, aid in enumerate(term_ids):
                    key = (w, int(aid))
                    term_set.add(key)
                    ensure_slot(key)
                    if key in slot_prev:
                        tr = slot_prev.pop(key)
                        tr["rew"] += float(term_rew[idx])
                        tr["done_after"] = 1.0
                        slot_traj[key].append(tr)
                        collected_transitions += 1
                    # Reset hidden state on episode end
                    slot_state[key] = model.init_state(1, device)
                    slot_done_next[key] = True

                # Process decision requests
                if len(dec_obs) > 0:
                    obs_rms.update(dec_obs)
                for idx, aid in enumerate(dec_ids):
                    key = (w, int(aid))
                    ensure_slot(key)
                    if key in slot_prev:
                        # Close previous transition (non-terminal)
                        tr = slot_prev.pop(key)
                        tr["rew"] += float(dec_rew[idx])
                        tr["done_after"] = 0.0
                        slot_traj[key].append(tr)
                        collected_transitions += 1
                    done_before = 1.0 if slot_done_next[key] else 0.0
                    slot_done_next[key] = False
                    worker_dec_indices[w].append((len(batch_keys), key))
                    batch_keys.append(key)
                    batch_obs_raw.append(dec_obs[idx])
                    batch_states.append(slot_state[key])
                    batch_dones_before.append(done_before)

            # 2. Single batched GPU forward across all ready agents
            if batch_keys:
                obs_norm = obs_rms.normalize(np.stack(batch_obs_raw, axis=0))
                obs_t = torch.from_numpy(obs_norm).to(device)
                st_in = torch.cat(batch_states, dim=0)
                with torch.no_grad():
                    acts_t, logps_t, vals_t, st_out = model.act_step(obs_t, st_in)
                acts_np = acts_t.cpu().numpy()
                logps_np = logps_t.cpu().numpy()
                vals_np = vals_t.cpu().numpy()

                for i, key in enumerate(batch_keys):
                    slot_prev[key] = {
                        "obs": obs_norm[i],
                        "act": acts_np[i],
                        "logp": float(logps_np[i]),
                        "val": float(vals_np[i]),
                        "rew": 0.0,
                        "done_before": batch_dones_before[i],
                        "init_state": batch_states[i].squeeze(0).cpu(),
                    }
                    slot_state[key] = st_out[i:i + 1]
                global_steps += len(batch_keys)

            # 3. Dispatch actions to all workers in parallel
            for w, c in enumerate(conns):
                idxs = worker_dec_indices[w]
                if idxs:
                    w_acts = np.stack([acts_np[i] for i, _ in idxs], axis=0)
                else:
                    w_acts = None
                c.send(("step", w_acts))

            # 4. PPO Update if buffer full (overlaps with Unity workers stepping!)
            if collected_transitions >= args.buffer_size:
                # Linear LR & Beta decay
                prog = min(1.0, global_steps / float(args.max_steps))
                frac = max(0.05, 1.0 - prog)
                cur_beta = args.beta * (1.0 - prog) if args.beta_schedule == "linear" else args.beta
                for pg in optimizer.param_groups:
                    pg["lr"] = args.lr * frac

                if not model.is_recurrent:
                    # True IID flat shuffling for non-temporal / tabular models
                    f_obs, f_act, f_logp, f_adv, f_ret, f_val = [], [], [], [], [], []
                    for key, trs in slot_traj.items():
                        if not trs:
                            continue
                        last_val = slot_prev[key]["val"] if key in slot_prev else 0.0
                        L = len(trs)
                        advs = np.zeros(L, dtype=np.float32)
                        gae = 0.0
                        for t in reversed(range(L)):
                            nonterm = 1.0 - trs[t]["done_after"]
                            next_v = trs[t + 1]["val"] if t + 1 < L else last_val
                            delta = trs[t]["rew"] + args.gamma * next_v * nonterm - trs[t]["val"]
                            gae = delta + args.gamma * args.gae_lambda * nonterm * gae
                            advs[t] = gae
                        vals_arr = np.array([tr["val"] for tr in trs], dtype=np.float32)
                        rets = advs + vals_arr
                        f_obs.append(np.stack([tr["obs"] for tr in trs]))
                        f_act.append(np.stack([tr["act"] for tr in trs]))
                        f_logp.append(np.array([tr["logp"] for tr in trs], dtype=np.float32))
                        f_adv.append(advs)
                        f_ret.append(rets)
                        f_val.append(vals_arr)
                        slot_traj[key] = []
                    collected_transitions = 0

                    if f_obs:
                        T_obs = torch.from_numpy(np.concatenate(f_obs, axis=0)).to(device)
                        T_act = torch.from_numpy(np.concatenate(f_act, axis=0)).to(device)
                        T_logp = torch.from_numpy(np.concatenate(f_logp, axis=0)).to(device)
                        T_adv = torch.from_numpy(np.concatenate(f_adv, axis=0)).to(device)
                        T_ret = torch.from_numpy(np.concatenate(f_ret, axis=0)).to(device)
                        T_val = torch.from_numpy(np.concatenate(f_val, axis=0)).to(device)
                        T_adv = (T_adv - T_adv.mean()) / (T_adv.std() + 1e-8)

                        N = T_obs.shape[0]
                        pl_sum = vl_sum = ent_sum = n_mb = 0.0
                        for _ in range(args.num_epochs):
                            perm = torch.randperm(N, device=device)
                            for mb_start in range(0, N, args.batch_size):
                                mb = perm[mb_start:mb_start + args.batch_size]
                                new_logp, ent, new_val = model.evaluate_flat(T_obs[mb], T_act[mb])
                                ratio = torch.exp(new_logp - T_logp[mb])
                                surr1 = ratio * T_adv[mb]
                                surr2 = torch.clamp(ratio, 1.0 - args.clip_eps, 1.0 + args.clip_eps) * T_adv[mb]
                                pg_loss = -torch.min(surr1, surr2).mean()
                                v_clip = T_val[mb] + torch.clamp(new_val - T_val[mb], -args.clip_eps, args.clip_eps)
                                v_loss = 0.5 * torch.max((new_val - T_ret[mb]).pow(2), (v_clip - T_ret[mb]).pow(2)).mean()
                                ent_mean = ent.mean()
                                loss = pg_loss + 0.5 * v_loss - cur_beta * ent_mean

                                optimizer.zero_grad()
                                loss.backward()
                                nn.utils.clip_grad_norm_(model.parameters(), 0.5)
                                optimizer.step()

                                pl_sum += pg_loss.item(); vl_sum += v_loss.item(); ent_sum += ent_mean.item(); n_mb += 1

                        writer.add_scalar("Losses/Policy Loss", pl_sum / n_mb, global_steps)
                        writer.add_scalar("Losses/Value Loss", vl_sum / n_mb, global_steps)
                        writer.add_scalar("Policy/Entropy", ent_sum / n_mb, global_steps)
                        writer.add_scalar("Policy/Beta", cur_beta, global_steps)
                        writer.add_scalar("Policy/Learning Rate", args.lr * frac, global_steps)
                        # Log action usage rates (especially useful for -moves 1)
                        writer.add_scalar("Action/PunchRate", ((T_act[..., 3] == 1) | (T_act[..., 4] == 1)).float().mean().item(), global_steps)
                        writer.add_scalar("Action/GrabRate", ((T_act[..., 3] == 2) | (T_act[..., 4] == 2)).float().mean().item(), global_steps)
                        writer.add_scalar("Action/RaiseRate", (T_act[..., 5] == 1).float().mean().item(), global_steps)
                        if args.moves:
                            writer.add_scalar("Action/JumpRate", (T_act[..., 6] == 1).float().mean().item(), global_steps)
                            writer.add_scalar("Action/KickRate", (T_act[..., 7] == 1).float().mean().item(), global_steps)
                            writer.add_scalar("Action/HeadbuttRate", (T_act[..., 8] == 1).float().mean().item(), global_steps)
                else:
                    # Compute per-slot GAE and slice into fixed seq_len chunks for recurrent models
                    seq_obs, seq_act, seq_logp, seq_adv, seq_ret, seq_val, seq_done, seq_st, seq_mask = [], [], [], [], [], [], [], [], []
                    for key, trs in slot_traj.items():
                        if not trs:
                            continue
                        last_val = slot_prev[key]["val"] if key in slot_prev else 0.0
                        L = len(trs)
                        advs = np.zeros(L, dtype=np.float32)
                        gae = 0.0
                        for t in reversed(range(L)):
                            nonterm = 1.0 - trs[t]["done_after"]
                            next_v = trs[t + 1]["val"] if t + 1 < L else last_val
                            delta = trs[t]["rew"] + args.gamma * next_v * nonterm - trs[t]["val"]
                            gae = delta + args.gamma * args.gae_lambda * nonterm * gae
                            advs[t] = gae
                        rets = advs + np.array([tr["val"] for tr in trs], dtype=np.float32)

                        S = args.seq_len
                        for start in range(0, L, S):
                            chunk = trs[start:start + S]
                            clen = len(chunk)
                            if clen < 4:
                                continue
                            o = np.zeros((S, OBS_DIM), dtype=np.float32)
                            a = np.zeros((S, len(action_branches)), dtype=np.int64)
                            lp = np.zeros((S,), dtype=np.float32)
                            av = np.zeros((S,), dtype=np.float32)
                            rt = np.zeros((S,), dtype=np.float32)
                            vl = np.zeros((S,), dtype=np.float32)
                            dn = np.zeros((S,), dtype=np.float32)
                            mk = np.zeros((S,), dtype=np.float32)
                            for j, tr in enumerate(chunk):
                                o[j] = tr["obs"]
                                a[j] = tr["act"]
                                lp[j] = tr["logp"]
                                av[j] = advs[start + j]
                                rt[j] = rets[start + j]
                                vl[j] = tr["val"]
                                dn[j] = tr["done_before"]
                                mk[j] = 1.0
                            seq_obs.append(o); seq_act.append(a); seq_logp.append(lp)
                            seq_adv.append(av); seq_ret.append(rt); seq_val.append(vl)
                            seq_done.append(dn); seq_mask.append(mk)
                            seq_st.append(chunk[0]["init_state"])
                        slot_traj[key] = []
                    collected_transitions = 0

                    if seq_obs:
                        T_obs = torch.from_numpy(np.stack(seq_obs)).to(device)
                        T_act = torch.from_numpy(np.stack(seq_act)).to(device)
                        T_logp = torch.from_numpy(np.stack(seq_logp)).to(device)
                        T_adv = torch.from_numpy(np.stack(seq_adv)).to(device)
                        T_ret = torch.from_numpy(np.stack(seq_ret)).to(device)
                        T_val = torch.from_numpy(np.stack(seq_val)).to(device)
                        T_done = torch.from_numpy(np.stack(seq_done)).to(device)
                        T_mask = torch.from_numpy(np.stack(seq_mask)).to(device)
                        T_st = torch.stack(seq_st).to(device)

                        valid_adv = T_adv[T_mask > 0.5]
                        T_adv = (T_adv - valid_adv.mean()) / (valid_adv.std() + 1e-8)

                        n_seqs = T_obs.shape[0]
                        seqs_per_mb = max(1, args.batch_size // args.seq_len)
                        pl_sum = vl_sum = ent_sum = n_mb = 0.0
                        for _ in range(args.num_epochs):
                            perm = torch.randperm(n_seqs, device=device)
                            for mb_start in range(0, n_seqs, seqs_per_mb):
                                mb = perm[mb_start:mb_start + seqs_per_mb]
                                new_logp, ent, new_val = model.evaluate_seq(
                                    T_obs[mb], T_act[mb], T_done[mb], T_st[mb]
                                )
                                m = T_mask[mb]
                                denom = m.sum().clamp_min(1.0)
                                ratio = torch.exp(new_logp - T_logp[mb])
                                surr1 = ratio * T_adv[mb]
                                surr2 = torch.clamp(ratio, 1.0 - args.clip_eps, 1.0 + args.clip_eps) * T_adv[mb]
                                pg_loss = -(torch.min(surr1, surr2) * m).sum() / denom

                                v_clip = T_val[mb] + torch.clamp(new_val - T_val[mb], -args.clip_eps, args.clip_eps)
                                v_loss = 0.5 * (torch.max((new_val - T_ret[mb]).pow(2), (v_clip - T_ret[mb]).pow(2)) * m).sum() / denom
                                ent_mean = (ent * m).sum() / denom
                                loss = pg_loss + 0.5 * v_loss - cur_beta * ent_mean

                                optimizer.zero_grad()
                                loss.backward()
                                nn.utils.clip_grad_norm_(model.parameters(), 0.5)
                                optimizer.step()

                                pl_sum += pg_loss.item(); vl_sum += v_loss.item(); ent_sum += ent_mean.item(); n_mb += 1

                        writer.add_scalar("Losses/Policy Loss", pl_sum / n_mb, global_steps)
                        writer.add_scalar("Losses/Value Loss", vl_sum / n_mb, global_steps)
                        writer.add_scalar("Policy/Entropy", ent_sum / n_mb, global_steps)
                        writer.add_scalar("Policy/Beta", cur_beta, global_steps)
                        writer.add_scalar("Policy/Learning Rate", args.lr * frac, global_steps)
                        # Log action usage rates (especially useful for -moves 1)
                        writer.add_scalar("Action/PunchRate", ((T_act[..., 3] == 1) | (T_act[..., 4] == 1)).float().mean().item(), global_steps)
                        writer.add_scalar("Action/GrabRate", ((T_act[..., 3] == 2) | (T_act[..., 4] == 2)).float().mean().item(), global_steps)
                        writer.add_scalar("Action/RaiseRate", (T_act[..., 5] == 1).float().mean().item(), global_steps)
                        if args.moves:
                            writer.add_scalar("Action/JumpRate", (T_act[..., 6] == 1).float().mean().item(), global_steps)
                            writer.add_scalar("Action/KickRate", (T_act[..., 7] == 1).float().mean().item(), global_steps)
                            writer.add_scalar("Action/HeadbuttRate", (T_act[..., 8] == 1).float().mean().item(), global_steps)

            # Receive next worker observations
            for w, c in enumerate(conns):
                tag, data = c.recv()
                assert tag == "step"
                latest[w] = data

            if global_steps >= next_summary:
                flush_summary()
                next_summary += args.summary_freq

            if next_save > 0 and global_steps >= next_save:
                mid_path = os.path.join(args.results_dir, args.run_id, f"ProtoFighter_{next_save}.pt")
                save_ckpt(mid_path)
                print(f"[CustomPPO] Checkpoint saved -> {mid_path}", flush=True)
                next_save += args.save_every

        # Save final checkpoint
        ckpt_path = os.path.join(args.results_dir, args.run_id, "ProtoFighter.pt")
        save_ckpt(ckpt_path)
        print(f"[CustomPPO] DONE {args.run_id} -> saved {ckpt_path}", flush=True)
    finally:
        for c in conns:
            try:
                c.send(("close", None))
            except Exception:
                pass
        for p in procs:
            p.join(timeout=5)
            if p.is_alive():
                p.terminate()
        writer.close()


if __name__ == "__main__":
    main()
