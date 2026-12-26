using System;
using ImGuiNET;
using RecompOne.Runtime.Config;
using RecompOne.Runtime.Hle;
using RecompOne.Runtime.Host.Window;

namespace LocalMods.Crt240;

/// A blur along the lines only, the way a composite (NTSC) signal softens a picture on
/// its way to the set: brightness a little, colour a good deal more, and nothing between
/// one line and the next. It runs in the game's own post-effect slot, on the game's
/// picture and before the menus, so the F1 text stays sharp and no frame is held back.
static class CrtBlur
{
    const string FxName = "crt240 blur", MenuKey = "Blur";
    const string LumaKey = "local.crt240.blur", ChromaKey = "local.crt240.bleed";
    const float MaxLuma = 2f, MaxChroma = 5f;

    // Both are the spread (sigma) in the game's own pixels. 0.85 is close to 1-2-1, which
    // turns a dither of alternate pixels into a flat tone.
    static readonly (string Name, float Luma, float Chroma)[] Presets =
        { ("Off", 0f, 0f), ("Light", 0.6f, 1.5f), ("Medium", 0.85f, 2.5f), ("Strong", 1.3f, 4f) };

    static float _luma, _chroma;
    static bool _on;

    static ViewConfig View => RecompOne.Runtime.Runtime.View;

    public static void Start()
    {
        _luma = Clamp(View.GetFloat(LumaKey, Presets[1].Luma), MaxLuma);
        _chroma = Clamp(View.GetFloat(ChromaKey, Presets[1].Chroma), MaxChroma);
        var menu = MenuRegistry.Menu(MenuKey);
        foreach (var p in Presets)
            menu.Check(p.Name, () => Near(p.Luma, _luma) && Near(p.Chroma, _chroma), _ => { Set(p.Luma, p.Chroma); Save(); });
        menu.Custom(Sliders);
        Apply();
    }

    public static void Stop()
    {
        MenuRegistry.Remove(MenuKey);
        if (_on && PostFx.Name == FxName) PostFx.Clear();
        _on = false;
    }

    public static void Sliders()
    {
        ImGui.Separator();
        ImGui.PushItemWidth(ImGui.GetFontSize() * 7f);
        float l = _luma, c = _chroma;
        bool changed = ImGui.SliderFloat("Blur", ref l, 0f, MaxLuma, "%.2f");
        bool done = ImGui.IsItemDeactivatedAfterEdit();
        changed |= ImGui.SliderFloat("Colour bleed", ref c, 0f, MaxChroma, "%.2f");
        done |= ImGui.IsItemDeactivatedAfterEdit();
        ImGui.PopItemWidth();
        if (changed) Set(l, c);
        if (done) Save();
    }

    static void Set(float luma, float chroma) { _luma = Clamp(luma, MaxLuma); _chroma = Clamp(chroma, MaxChroma); Apply(); }

    static void Save()
    {
        View.SetFloat(LumaKey, _luma); View.SetFloat(ChromaKey, _chroma);
        ConfigManager.SaveView(PanelManager.Panels);
        Console.WriteLine($"[crt240] blur {_luma:0.00}, colour bleed {_chroma:0.00}");
    }

    static void Apply()
    {
        bool on = _luma > 0.01f || _chroma > 0.01f;
        if (!on) { if (_on && PostFx.Name == FxName) PostFx.Clear(); _on = false; return; }
        // Another mod's effect is left alone; there is one slot.
        if (PostFx.Active && PostFx.Name != FxName) { Console.WriteLine($"[crt240] no blur: {PostFx.Name ?? "another effect"} is in use"); return; }
        if (!_on || PostFx.Name != FxName) PostFx.Set(PostFx.FragmentHeader + Shader, FxName);
        _on = true;
        PostFx.SetParam("uLuma", _luma);
        PostFx.SetParam("uChroma", _chroma);
    }

    static float Clamp(float v, float max) => float.IsFinite(v) ? Math.Clamp(v, 0f, max) : 0f;
    static bool Near(float a, float b) => Math.Abs(a - b) < 0.005f;

    // uTexSize is the picture at the render scale; its height over 240 is one game pixel.
    const string Shader = """

        uniform float uLuma;
        uniform float uChroma;
        float w(float x, float s) { return s < 0.01 ? (x == 0.0 ? 1.0 : 0.0) : exp(-0.5 * x * x / (s * s)); }
        void main() {
            float px = max(1.0, floor(uTexSize.y / 240.0 + 0.5)) / uTexSize.x;
            const vec3 Y = vec3(0.299, 0.587, 0.114);
            float ySum = 0.0, yW = 0.0, cW = 0.0;
            vec3 cSum = vec3(0.0);
            for (int i = -12; i <= 12; i++) {
                float x = float(i);
                vec3 c = texture(uTex, vec2(vUv.x + x * px, vUv.y)).rgb;
                float y = dot(c, Y), a = w(x, uLuma), b = w(x, uChroma);
                ySum += y * a; yW += a;
                cSum += (c - y) * b; cW += b;
            }
            oColor = vec4(clamp(ySum / yW + cSum / cW, 0.0, 1.0), 1.0);
        }
        """;
}
