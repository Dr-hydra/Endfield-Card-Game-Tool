# SPDX-License-Identifier: AGPL-3.0-only
"""Export HyperDou-Net v1.0 for public-history play (build time only).

Usage: python tools/export_hyperdou.py <upstream checkout> <weights.pt> <output.onnx>
Requires torch 2.7, onnx 1.18, numpy, onnxruntime. See THIRD-PARTY.md.
"""
import sys
from pathlib import Path
import types
import numpy as np
import torch
import torch.nn.functional as F
import onnx
import onnxruntime as ort

# Import only the neural network, without initializing the simulator or the search engine.
package = types.ModuleType("hyperdou")
package.__path__ = [str(Path(sys.argv[1]) / "hyperdou")]
sys.modules["hyperdou"] = package
from hyperdou.ftt_model import FTTActorV6, _apply_rope


class Play(torch.nn.Module):
    """Reconstruct this seat's temporal state from only this seat's observations.

    In an actual game the assistant may miss a turn, be corrected or follow a
    different suggestion. Do not rely on a mutable cache or on hidden hands.
    The gaps between positions correspond to the other players' public actions.
    """
    def __init__(self, actor):
        super().__init__()
        self.actor = actor

    def forward(self, ranks, state, positions):
        h = self.actor.embed(ranks, state)
        dist = positions[:, None] - positions[None, :]
        visible = (dist >= 0) & (dist < 64)
        for block in self.actor.blocks:
            a = block.attn_t
            x = block.norm_t(h).transpose(0, 1)
            t = x.shape[1]
            cos, sin = a.rope_cos[positions], a.rope_sin[positions]
            q = _apply_rope(a.q_proj(x).reshape(16, t, 6, 64).transpose(1, 2), cos, sin)
            k = _apply_rope(a.k_proj(x).reshape(16, t, 2, 64).transpose(1, 2), cos, sin)
            v = a.v_proj(x).reshape(16, t, 2, 64).transpose(1, 2)
            y = F.scaled_dot_product_attention(q, a._repeat_kv(k), a._repeat_kv(v), attn_mask=visible)
            h = h + a.o_proj(y.transpose(1, 2).reshape(16, t, 384)).transpose(0, 1)
            h = h + block.attn_f(block.norm_f(h))
            h = h + block.ffn(block.norm_ff(h))
        return self.actor._readout(h[-1:])


def store_exact_bf16(output):
    """Recover the original BF16 payload only for tensors that round-trip bit for bit.

    The graph casts these constants back to float32 before use. This keeps CPU
    execution identical, including on machines without native BF16 arithmetic.
    """
    model = onnx.load(str(output))
    casts = []
    for tensor in model.graph.initializer:
        if tensor.data_type != onnx.TensorProto.FLOAT:
            continue
        values = onnx.numpy_helper.to_array(tensor).view("<u4")
        if (values & 0xffff).any():
            continue
        name = tensor.name
        data = (values >> 16).astype("<u2").tobytes()
        tensor.CopyFrom(onnx.helper.make_tensor(name + ".bf16", onnx.TensorProto.BFLOAT16,
                                               list(tensor.dims), data, raw=True))
        casts.append(onnx.helper.make_node("Cast", [tensor.name], [name], to=onnx.TensorProto.FLOAT))
    nodes = list(model.graph.node)
    del model.graph.node[:]
    model.graph.node.extend(casts + nodes)
    onnx.checker.check_model(model)
    onnx.save(model, str(output))
    print(f"Stored {len(casts)} tensors in lossless BF16 storage.")


@torch.no_grad()
def export(weights, output):
    torch.manual_seed(125)
    torch.set_num_threads(2)
    params = torch.load(weights, weights_only=True, map_location="cpu")
    actor = FTTActorV6(**params["actor_cfg"]).eval()
    actor.load_state_dict(params["eval_ema"])
    model = Play(actor).eval()
    ranks = torch.randint(0, 5, (30, 15, 8), dtype=torch.uint8)
    state = torch.randint(0, 20, (30, 30), dtype=torch.uint8)
    state[:, 4] = 1
    positions = torch.tensor([i * 3 + (i % 3) for i in range(30)])
    args = (ranks, state, positions)
    torch.onnx.export(model, args, output, opset_version=18, dynamo=False,
                      input_names=["ranks", "state", "positions"], output_names=["logits"],
                      dynamic_axes={k: {0: "steps"} for k in ("ranks", "state", "positions")})
    store_exact_bf16(output)
    options = ort.SessionOptions()
    options.intra_op_num_threads = 2
    runtime = ort.InferenceSession(str(output), sess_options=options, providers=["CPUExecutionProvider"])
    cache = actor.init_kv_caches(1, device=torch.device("cpu"), dtype=torch.float32)
    previous = -1
    for i, step in enumerate(positions.tolist()):
        actor.advance_caches_empty(cache, step - previous - 1)
        previous = step
        expected = actor.forward_step(ranks[i:i+1], state[i:i+1], cache, torch.tensor([0]))
        inputs = {k.name: x[:i+1].numpy() for k, x in zip(runtime.get_inputs(), args)}
        got = runtime.run(None, inputs)[0]
        np.testing.assert_allclose(got, expected.numpy(), atol=0.001, rtol=0.0005)
        assert np.argmax(got) == expected.argmax().item()
    print("Verified all 30 reference steps, including cache rollover.")


if __name__ == "__main__":
    export(Path(sys.argv[2]), Path(sys.argv[3]))
