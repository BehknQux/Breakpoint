"""ComfyUI node: makes FLUX outputs tile. Copy into C:/ComfyUI/custom_nodes."""
import random
import torch


class SeamlessTile:
    @classmethod
    def INPUT_TYPES(cls):
        return {"required": {"model": ("MODEL",)}}

    RETURN_TYPES = ("MODEL",)
    FUNCTION = "patch"
    CATEGORY = "breakpoint"

    def patch(self, model):
        rng = random.Random(0)

        # Roll the latent by a new offset on every step, so no position is ever "the edge".
        def wrapper(apply_model, args):
            x = args["input"]
            shift = (rng.randrange(x.shape[-2]), rng.randrange(x.shape[-1]))
            out = apply_model(torch.roll(x, shift, (-2, -1)), args["timestep"], **args["c"])
            return torch.roll(out, (-shift[0], -shift[1]), (-2, -1))

        patched = model.clone()
        patched.set_model_unet_function_wrapper(wrapper)
        return (patched,)


class SeamlessPad:
    """Wrap-pads the latent so the VAE decodes the edges with their real neighbours; crop 8x pad after."""

    @classmethod
    def INPUT_TYPES(cls):
        return {"required": {"samples": ("LATENT",), "pad": ("INT", {"default": 4, "min": 0, "max": 32})}}

    RETURN_TYPES = ("LATENT",)
    FUNCTION = "run"
    CATEGORY = "breakpoint"

    def run(self, samples, pad):
        x = torch.nn.functional.pad(samples["samples"], (pad, pad, pad, pad), mode="circular")
        return ({**samples, "samples": x},)


NODE_CLASS_MAPPINGS = {"SeamlessTile": SeamlessTile, "SeamlessPad": SeamlessPad}
