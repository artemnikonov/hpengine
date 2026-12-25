// Shaders: blobs from shaders/classic.hlsl (shaders/build.sh), Hud/shaders/hud.hlsl (Hud/shaders/build.sh) and
// Hp3/shaders/ue2ff.hlsl (Hp3/shaders/build.sh),
// embedded in the assembly: SPIR-V (Vulkan), DXIL (D3D12), MSL (Metal). The device picks the format (Renderer.Create).
// The fragment formula and bindings are described in classic.hlsl itself.
using System.Reflection;
using SDL;

namespace HPEngine
{
    static class Shaders
    {
        public const SDL_GPUShaderFormat Supported = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV
            | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;

        // First device-supported format with a blob; 0 means none.
        public static SDL_GPUShaderFormat Pick(SDL_GPUShaderFormat device)
        {
            foreach (var f in new[] { SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL })
                if ((device & f) != 0) return f;
            return 0;
        }

        // set: "classic" (shaders/) | "hud" (Hud/shaders/) | "ue2ff", "ue2gamma", "ue2gather" (Hp3/shaders/); stage: "vert" | "frag" | "comp".
        // For MSL: source text (SDL compiles it itself).
        public static byte[] Load(string set, string stage, SDL_GPUShaderFormat fmt)
        {
            string ext = fmt switch
            {
                SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV => "spv",
                SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL => "dxil",
                SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL => "msl",
                _ => throw new ArgumentException($"shader format {fmt} is not built"),
            };
            string name = $"HPEngine.shaders.{set}.{stage}.{ext}";
            using Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"no embedded blob {name} (shaders/build.sh)");
            var ms = new MemoryStream();
            s.CopyTo(ms);
            byte[] code = ms.ToArray();
            // HPENGINE_TEST_SHADER_SALT=<text> (a measurement aid, Metal only): a comment at the end of every MSL source, so
            // the system's shader cache holds none of them and the run pays a first launch's compiles (the cache itself,
            // shared with the player's game, is not touched).
            if (ext == "msl" && Environment.GetEnvironmentVariable("HPENGINE_TEST_SHADER_SALT") is { Length: > 0 } salt)
            {
                int n = code.Length; while (n > 0 && code[n - 1] == 0) n--;
                byte[] tail = System.Text.Encoding.ASCII.GetBytes("\n// " + salt + "\n");
                var salted = new byte[n + tail.Length + (code.Length - n)];
                Array.Copy(code, salted, n); tail.CopyTo(salted, n);
                code = salted;
            }
            return code;
        }

        public static string Name(SDL_GPUShaderFormat fmt) => fmt switch
        {
            SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV => "SPIR-V",
            SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL => "DXIL",
            SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL => "MSL",
            _ => fmt.ToString(),
        };
    }
}
