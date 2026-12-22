using System;
using System.Collections.Generic;
using System.Linq;
using RecompOne.Runtime.Events;
using RecompOne.Runtime.Hle;
using RecompOne.Runtime.Modding;
using Silk.NET.OpenGL;

namespace LocalMods.TextureSlotFix;

/// GL forbids two sampler uniforms of different types on one texture unit, even if
/// the shader never reads one of them. Samplers never given a unit default to 0,
/// where the game's sampler2D lives. This moves only the clashing ones.
public sealed class TextureSlotFixMod : IMod
{
    const uint MaxProgramId = 512;
    static Action<VSyncEvent>? _tick;
    static int _frame;
    static readonly HashSet<string> _said = new();

    public void OnLoad()
    {
        _tick = _ => Tick();
        Event.AddListener(_tick);
        Console.WriteLine("[slotfix] loaded");
    }

    public void OnUnload()
    {
        if (_tick != null) Event.RemoveListener(_tick);
        _tick = null;
    }

    public void DrawSettings() { }

    static void Tick()
    {
        if (_frame++ % 60 != 0) return;
        var gl = GpuGlAccess.Gl;
        if (gl == null) return;
        try { for (uint p = 1; p <= MaxProgramId; p++) if (gl.IsProgram(p)) Fix(gl, p); }
        catch (Exception ex) { if (_said.Add("ex")) Console.WriteLine("[slotfix] " + ex); }
    }

    static void Fix(GL gl, uint p)
    {
        gl.GetProgram(p, ProgramPropertyARB.LinkStatus, out int linked);
        if (linked == 0) return;
        gl.GetProgram(p, ProgramPropertyARB.ActiveUniforms, out int n);
        var all = new List<(string Name, string Type, int Loc, int Unit)>();
        for (uint i = 0; i < n; i++)
        {
            string name = gl.GetActiveUniform(p, i, out int size, out UniformType type);
            string t = type.ToString();
            if (!t.Contains("Sampler", StringComparison.OrdinalIgnoreCase)) continue;
            string root = name.EndsWith("[0]") ? name[..^3] : name;
            for (int k = 0; k < size; k++)
            {
                int loc = gl.GetUniformLocation(p, size > 1 ? $"{root}[{k}]" : name);
                if (loc < 0) continue;
                gl.GetUniform(p, loc, out int unit);
                all.Add((name, t, loc, unit));
            }
        }
        var used = all.Select(s => s.Unit).ToHashSet();
        foreach (var g in all.GroupBy(s => s.Unit).ToList())
        {
            var types = g.GroupBy(s => s.Type).OrderByDescending(x => x.Key == "Sampler2D").ToList();
            foreach (var clash in types.Skip(1))
            {
                int free = 31;
                while (free > 0 && used.Contains(free)) free--;
                used.Add(free);
                foreach (var s in clash) gl.ProgramUniform1(p, s.Loc, free);
                string line = $"[slotfix] program {p}: {string.Join(",", clash.Select(s => s.Name))} ({clash.Key}) slot {g.Key} -> {free}, clashed with {string.Join(",", types[0].Select(s => s.Name))} ({types[0].Key})";
                if (_said.Add(line)) Console.WriteLine(line);
            }
        }
    }
}
