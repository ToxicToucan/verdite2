using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ImGuiNET;
using RecompOne.Runtime.Hle;
using Silk.NET.OpenGL;

namespace LocalMods.Crt240;

/// A second font atlas holding Windows' own hinted Tahoma drawn as 1-bit pixels at its
/// real size, swapped in for the menu on a 240-line screen. The game's atlas is kept
/// untouched and put back on a bigger screen.
static unsafe class PixelFont
{
    const int Px = 11;                       // Tahoma 8pt: the classic Windows menu size
    static ImFontAtlas* _ours, _theirs;
    static ImFont* _theirDefault;
    static readonly List<GCHandle> Pins = new();

    public static bool Active { get; private set; }

    public static void Use(bool on)
    {
        if (on == Active) return;
        var io = ImGui.GetIO().NativePtr;
        if (on)
        {
            if (_ours == null) _ours = Create();
            _theirs = io->Fonts; _theirDefault = io->FontDefault;
            io->Fonts = _ours; io->FontDefault = null;
        }
        else { io->Fonts = _theirs; io->FontDefault = _theirDefault; }
        Active = on;
    }

    sealed record Glyph(ushort Code, int W, int H, int X, int Y, int Advance, byte[] Bits, int Stride);

    static ImFontAtlas* Create()
    {
        var glyphs = Rasterise(out int ascent, out int height);
        var atlas = ImGuiNative.ImFontAtlas_ImFontAtlas();
        byte[] text = Resource("NotoSans-Regular.ttf"), icons = Resource("fa-solid-900.ttf");

        // The base font only supplies line metrics; every letter below replaces its own.
        var cfg = ImGuiNative.ImFontConfig_ImFontConfig();
        cfg->FontDataOwnedByAtlas = 0; cfg->OversampleH = 1; cfg->OversampleV = 1; cfg->PixelSnapH = 1;
        var font = ImGuiNative.ImFontAtlas_AddFontFromMemoryTTF(atlas, Pin(text), text.Length, height, cfg, (ushort*)Pin(new ushort[] { 0x20, 0x17F, 0x2010, 0x2122, 0 }));
        var ic = ImGuiNative.ImFontConfig_ImFontConfig();
        ic->FontDataOwnedByAtlas = 0; ic->MergeMode = 1; ic->PixelSnapH = 1; ic->OversampleH = 1; ic->GlyphMinAdvanceX = 10;
        ImGuiNative.ImFontAtlas_AddFontFromMemoryTTF(atlas, Pin(icons), icons.Length, 9, ic, (ushort*)Pin(new ushort[] { 0xE005, 0xF8FF, 0 }));

        var ids = new List<(int Id, Glyph G)>();
        foreach (var g in glyphs)
            ids.Add((ImGuiNative.ImFontAtlas_AddCustomRectFontGlyph(atlas, font, g.Code, Math.Max(1, g.W), Math.Max(1, g.H), g.Advance, new System.Numerics.Vector2(g.X, ascent - g.Y)), g));

        if (ImGuiNative.ImFontAtlas_Build(atlas) == 0) throw new InvalidOperationException("font atlas build failed");
        byte* px; int tw, th, bpp;
        ImGuiNative.ImFontAtlas_GetTexDataAsRGBA32(atlas, &px, &tw, &th, &bpp);
        foreach (var (id, g) in ids)
        {
            var r = ImGuiNative.ImFontAtlas_GetCustomRectByIndex(atlas, id);
            for (int y = 0; y < Math.Max(1, g.H); y++)
                for (int x = 0; x < Math.Max(1, g.W); x++)
                {
                    bool lit = g.W > 0 && g.H > 0 && (g.Bits[y * g.Stride + (x >> 3)] & (0x80 >> (x & 7))) != 0;
                    ((uint*)px)[(r->Y + y) * tw + r->X + x] = lit ? 0xFFFFFFFFu : 0x00FFFFFFu;
                }
        }

        var gl = GpuGlAccess.Gl ?? throw new InvalidOperationException("no OpenGL yet");
        gl.GetInteger(GetPName.TextureBinding2D, out int old);
        gl.GetInteger(GetPName.UnpackAlignment, out int align); gl.GetInteger(GetPName.UnpackRowLength, out int row);
        gl.GetInteger(GetPName.PixelUnpackBufferBinding, out int pbo);
        gl.BindBuffer(BufferTargetARB.PixelUnpackBuffer, 0); gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4); gl.PixelStore(PixelStoreParameter.UnpackRowLength, 0);
        uint tex = gl.GenTexture(); gl.BindTexture(TextureTarget.Texture2D, tex);
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)tw, (uint)th, 0, PixelFormat.Rgba, PixelType.UnsignedByte, px);
        int nearest = (int)GLEnum.Nearest;
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, nearest); gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, nearest);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 0);
        gl.BindTexture(TextureTarget.Texture2D, (uint)old); gl.BindBuffer(BufferTargetARB.PixelUnpackBuffer, (uint)pbo);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, align); gl.PixelStore(PixelStoreParameter.UnpackRowLength, row);
        ImGuiNative.ImFontAtlas_SetTexID(atlas, (IntPtr)tex);
        Console.WriteLine($"[crt240] pixel font: {glyphs.Count} letters, {height} lines tall");
        return atlas;
    }

    static List<Glyph> Rasterise(out int ascent, out int height)
    {
        var list = new List<Glyph>();
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero), f = CreateFontW(-Px, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 3 /*NONANTIALIASED*/, 0, "Tahoma"), was = SelectObject(dc, f);
        try
        {
            var tm = new byte[64]; GetTextMetricsW(dc, tm);
            height = BitConverter.ToInt32(tm, 0); ascent = BitConverter.ToInt32(tm, 4);
            var mat = new MAT2 { m11 = 0x10000, m22 = 0x10000 };
            for (int c = 0x20; c <= 0x2122; c++)
            {
                if (c == 0x7F) c = 0xA0;
                if (c == 0x180) c = 0x2010;
                var gi = new ushort[1];
                if (GetGlyphIndicesW(dc, ((char)c).ToString(), 1, gi, 1) != 1 || gi[0] == 0xFFFF) continue;
                uint size = GetGlyphOutlineW(dc, (uint)c, 1, out var gm, 0, null, ref mat);
                if (size == uint.MaxValue) continue;
                var bits = new byte[size];
                if (size > 0) GetGlyphOutlineW(dc, (uint)c, 1, out gm, size, bits, ref mat);
                int w = size > 0 ? (int)gm.w : 0, h = size > 0 ? (int)gm.h : 0;
                list.Add(new Glyph((ushort)c, w, h, gm.x, size > 0 ? gm.y : 0, gm.incX, bits, (w + 31) / 32 * 4));
            }
        }
        finally { SelectObject(dc, was); DeleteObject(f); DeleteDC(dc); }
        if (list.Count < 90) throw new InvalidOperationException("Tahoma could not be drawn");
        return list;
    }

    static void* Pin(object data) { var h = GCHandle.Alloc(data, GCHandleType.Pinned); Pins.Add(h); return (void*)h.AddrOfPinnedObject(); }

    static byte[] Resource(string file)
    {
        using var s = typeof(GpuGlAccess).Assembly.GetManifestResourceStream("RecompOne.Runtime.Host.Window.Assets." + file) ?? throw new InvalidOperationException(file + " missing");
        var b = new byte[s.Length]; s.ReadExactly(b); return b;
    }

    [StructLayout(LayoutKind.Sequential)] struct MAT2 { public int m11, m12, m21, m22; }
    [StructLayout(LayoutKind.Sequential)] struct GLYPHMETRICS { public uint w, h; public int x, y; public short incX, incY; }
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr d);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr d);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr d, IntPtr o);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int e, int o, int wt, uint i, uint u, uint s, uint cs, uint op, uint cp, uint q, uint pf, string n);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool GetTextMetricsW(IntPtr d, byte[] tm);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern uint GetGlyphIndicesW(IntPtr d, string s, int n, ushort[] g, uint f);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern uint GetGlyphOutlineW(IntPtr d, uint c, uint f, out GLYPHMETRICS m, uint n, byte[]? b, ref MAT2 t);
}
