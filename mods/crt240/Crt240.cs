using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ImGuiNET;
using Kf2;
using RecompOne.Runtime.Events;
using RecompOne.Runtime.Host;
using RecompOne.Runtime.Host.Window;
using RecompOne.Runtime.Modding;
using Verdite.Core;
using HostWindow = RecompOne.Runtime.Host.HostWindow;

namespace LocalMods.Crt240;

public sealed class Crt240Mod : IMod
{
    const string CrtMonitorId = "VMMC74E";   // the JVC, by monitor id: \\.\DISPLAYn names swap
    const uint GameW = 320, GameH = 240, Hz = 60;
    const float SmallScreen = 300f, SmallScale = 0.5f;

    static Action<VSyncEvent>? _tick;
    static bool _tried;
    static float _normalScale = 1f;
    static bool _small;
    static int _frame;

    public void OnLoad() { _tick = _ => Tick(); Event.AddListener(_tick); Console.WriteLine("[crt240] loaded"); }

    public void OnUnload()
    {
        if (_tick != null) Event.RemoveListener(_tick);
        _tick = null;
        _menuUp = false;
        if (_heldMouse) { _heldMouse = false; Mouse.Suspend(false); }
        NarrowSidebar(false);
        if (_small) { PixelFont.Use(false); SetScale(_normalScale); }
        _small = false; _tried = false;
    }

    public void DrawSettings() { }

    static void Tick()
    {
        if (_frame++ < 10) return;
        try { ScreenMode(); MenuSize(); MenuPause(); }
        catch (Exception ex) { Console.WriteLine("[crt240] " + ex); OnFail(); }
    }

    static void OnFail() { _menuUp = false; if (_tick != null) Event.RemoveListener(_tick); _tick = null; }

    static void ScreenMode()
    {
        var view = RecompOne.Runtime.Runtime.View;
        bool exclusive = view.Fullscreen && !view.Borderless;
        if (!exclusive) { _tried = false; return; }
        if (_tried) return;
        _tried = true;

        string? dev = CrtUnderWindow();
        if (dev == null) { Console.WriteLine("[crt240] not on the JVC, mode left alone"); return; }
        var now = New(); EnumDisplaySettingsW(dev, -1, ref now);
        if (now.h != GameH || now.w == GameW) { Console.WriteLine($"[crt240] {now.w}x{now.h}: mode left alone"); return; }

        // Only a mode the driver already lists: never invent a timing for this TV.
        var want = New(); bool found = false;
        for (int i = 0; EnumDisplaySettingsW(dev, i, ref want); i++)
            if (want.w == GameW && want.h == GameH && want.hz == Hz && (want.fl & 2) == 0 && want.bpp == now.bpp) { found = true; break; }
        if (!found) { Console.WriteLine("[crt240] no 320x240 mode"); return; }

        HostWindow.SetFullscreen(false);
        // CDS_FULLSCREEN: temporary, not saved; Windows puts the desktop mode back.
        int r = ChangeDisplaySettingsExW(dev, ref want, IntPtr.Zero, 4, IntPtr.Zero);
        HostWindow.SetFullscreen(true);
        Console.WriteLine($"[crt240] {now.w}x{now.h} -> {want.w}x{want.h}@{want.hz}, result {r}");
    }

    static void MenuSize()
    {
        float h = ImGui.GetIO().DisplaySize.Y;
        if (h <= 0) return;
        bool small = h <= SmallScreen;
        // The menu's own scale box resets the text size; the pixel font is only sharp at 1.
        if (small && _small && PixelFont.Active) ImGui.GetIO().FontGlobalScale = 1f;
        if (small == _small) return;
        var view = RecompOne.Runtime.Runtime.View;
        if (small) { _normalScale = view.UiScale; SetScale(SmallScale); }
        else SetScale(_normalScale);
        _small = small;
        try { PixelFont.Use(small); if (small) ImGui.GetIO().FontGlobalScale = 1f; }
        catch (Exception ex) { Console.WriteLine("[crt240] pixel font unavailable, using the normal one: " + ex.Message); }
        try { NarrowSidebar(small); } catch (Exception ex) { Console.WriteLine("[crt240] settings list left as it is: " + ex.Message); }
        Console.WriteLine($"[crt240] menu scale {(small ? SmallScale : _normalScale)} for {h} lines");
    }

    // F1 up, or one of its windows: the world stands still and the pointer is free.
    static volatile bool _menuUp;
    static bool _pauseAsked, _heldMouse;

    static void MenuPause()
    {
        var view = RecompOne.Runtime.Runtime.View;
        bool up = PopupManager.AnyOpen || (!view.HideTopBar && !view.AutoHideMenuBar);
        if (!_pauseAsked) { _pauseAsked = true; FramePacing.PauseWhen(() => _menuUp); }
        if (up == _menuUp) return;
        _menuUp = up;
        // A game menu may already hold the pointer free; then it is not ours to give back.
        if (up && !Mouse.Suspended) { Mouse.Suspend(true); _heldMouse = true; }
        else if (!up && _heldMouse) { _heldMouse = false; Mouse.Suspend(false); }
    }

    // The Settings window's list is a fixed 180 wide, more than half of a 320 screen.
    static IDisposable? _sidebar;

    static void NarrowSidebar(bool on)
    {
        if (on == (_sidebar != null)) return;
        if (!on) { _sidebar!.Dispose(); _sidebar = null; return; }
        var m = typeof(PopupManager).Assembly.GetType("RecompOne.Runtime.Host.Window.SettingsPopup")
            ?.GetMethod("DrawSidebar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (m == null) { Console.WriteLine("[crt240] settings list not found, left as it is"); return; }
        // The game's own hooking library, by reflection: mods are not compiled against it.
        var hook = System.Reflection.Assembly.Load("MonoMod.RuntimeDetour").GetType("MonoMod.RuntimeDetour.ILHook", true)!;
        foreach (var ctor in hook.GetConstructors())
        {
            var ps = ctor.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(System.Reflection.MethodBase)) continue;
            var edit = Delegate.CreateDelegate(ps[1].ParameterType, typeof(Crt240Mod).GetMethod(nameof(EditSidebar), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            _sidebar = (IDisposable)ctor.Invoke(new object[] { m, edit });
            return;
        }
        Console.WriteLine("[crt240] no hook available, settings list left as it is");
    }

    static void EditSidebar(object il)
    {
        var list = (System.Collections.IEnumerable)il.GetType().GetProperty("Instrs")!.GetValue(il)!;
        foreach (var i in list)
        {
            var operand = i.GetType().GetProperty("Operand")!;
            if (operand.GetValue(i) is float f && f == 180f) { operand.SetValue(i, 66f); return; }
        }
        Console.WriteLine("[crt240] settings list width not found");
    }

    // The style is baked at the size asked for, then the saved setting is put straight
    // back, so the small size is never written to interface.ini.
    static void SetScale(float s)
    {
        var view = RecompOne.Runtime.Runtime.View;
        float saved = view.UiScale;
        view.UiScale = s;
        try { ImGui.GetIO().FontGlobalScale = s; Theme.Apply(); }
        finally { view.UiScale = saved; }
    }

    static string? CrtUnderWindow()
    {
        IntPtr hwnd = Process.GetCurrentProcess().MainWindowHandle;
        var mi = new MONITORINFOEX { cb = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 1), ref mi)) return null;
        var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        return EnumDisplayDevicesW(mi.dev, 0, ref d, 0) && d.id.Contains(CrtMonitorId) ? mi.dev : null;
    }

    static DEVMODE New() => new DEVMODE { sz = (ushort)Marshal.SizeOf<DEVMODE>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string n; public ushort sv, dv, sz, ex; public uint f; public int x, y; public uint o, fo;
        public short c, d, yr, tt, col; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string fn; public ushort lp; public uint bpp, w, h, fl, hz, a, b, cc, dd, e, ff, g, hh;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DISPLAY_DEVICE
    {
        public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string n; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string s; public uint f;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string k;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEX
    { public int cb; public int l, t, r, b, wl, wt, wr, wb; public uint fl; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev; }

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string d, int i, ref DEVMODE m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string d, uint i, ref DISPLAY_DEVICE x, uint f);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string d, ref DEVMODE m, IntPtr h, uint f, IntPtr p);
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr h, ref MONITORINFOEX m);
}
