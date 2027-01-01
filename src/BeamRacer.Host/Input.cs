using NesCore;
using NesCore.Arcade;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// Live host input for the emulation thread: keyboard / mouse buttons (only while one of our windows is in front) and controllers
/// (also in the background if the user allows it), resolved through the user's bindings (<see cref="InputResolver"/>).
/// No allocation per frame: the player &lt;-&gt; controller assignment is recomputed only when a controller connects / disconnects
/// or the bindings change.
/// </summary>
public sealed class Input
{
    readonly IHostPlatform _platform;
    /// <summary>The controllers (the platform's).</summary>
    public readonly IPadBackend Devices;
    volatile InputResolver _res = new(InputMap.Defaults());
    // assignment cache (emulation thread)
    InputResolver? _assignRes;
    int _assignVer = -1;
    PadDevice[] _assignDevs = Array.Empty<PadDevice>();
    int[][] _assign = { Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>() };
    ulong[] _masks = new ulong[8];
    ulong _anyPads;
    ulong _hotPrev;

    /// <summary>The bindings in effect (replace to apply new ones; any thread).</summary>
    public InputResolver Resolver { get => _res; set => _res = value; }

    /// <summary>Reads the keyboard and controllers of <paramref name="platform"/>.</summary>
    public Input(IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        _platform = platform;
        Devices = platform.Pads;
    }

    /// <summary>The keyboard and mouse buttons (the platform's).</summary>
    public KeyReader KeyState => _platform.Keys;

    /// <summary>The mouse pointer in screen pixels (the platform's).</summary>
    public bool CursorPosition(out int x, out int y) => _platform.CursorPosition(out x, out y);

    /// <summary>One of the app's windows is in front.</summary>
    public bool AppActive() => _platform.AppActive();

    /// <summary>The PC keyboard is captured by an emulated keyboard (EmulatorHost.Keyboard.cs): keys drive no pad and no held hotkey.</summary>
    public volatile bool KeyboardCaptured;

    /// <summary>Family BASIC keyboard mode (UI thread writes, emulation thread reads): the PC keyboard types on the Family BASIC
    /// keyboard (<see cref="FamilyKeyboardKeys"/>) and drives no buttons or held hotkeys; controllers keep working.</summary>
    public volatile bool KeyboardMode;
    /// <summary>Keyboard mode is on and the running game has the keyboard plugged in (set by <see cref="Apply"/>).</summary>
    volatile bool _typing;

    KeyReader? Keys(bool active) => active && !_typing && !KeyboardCaptured ? _platform.Keys : null;

    /// <summary>The console of the running game (set by <see cref="Apply"/>): which shoulder buttons are free for their role.</summary>
    volatile ConsoleSystem _system = ConsoleSystem.Nes;

    public bool FastForwardHeld { get { var r = _res; return r.Held(Hotkey.FastForward, Keys(AppActive()), _anyPads, false) || (_anyPads & r.Shoulders(_system).FastForward) != 0; } }
    public bool RewindHeld { get { var r = _res; return r.Held(Hotkey.Rewind, Keys(AppActive()), _anyPads, false) || (_anyPads & r.Shoulders(_system).Rewind) != 0; } }
    /// <summary>UI thread: a hotkey's key / controller combination is down right now (frame advance / rewind hold-to-repeat).</summary>
    public bool HotkeyHeld(Hotkey h) => _res.Held(h, Keys(AppActive()), _hotPrev | _anyPads, false);

    /// <summary>The arcade panel (a Vs. System's coin door): the coin, Service, Test and Tilt hotkeys held now, into the sampler's
    /// panel byte, which travels in the frame (movies and netplay replay a coin). <paramref name="plugged"/>: the running game has
    /// a coin door (else the byte stays empty).</summary>
    public void ApplyPanel(InputSampler s, bool plugged)
    {
        ArgumentNullException.ThrowIfNull(s);
        s.PanelPlugged = plugged;
        if (!plugged) { s.Panel.Hold(0); return; }
        var r = _res;
        var k = Keys(AppActive());
        int b = 0;
        if (r.Held(Hotkey.VsCoin1, k, _anyPads, false)) b |= ArcadePanel.Coin1;
        if (r.Held(Hotkey.VsCoin2, k, _anyPads, false)) b |= ArcadePanel.Coin2;
        if (r.Held(Hotkey.ArcadeCoin3, k, _anyPads, false)) b |= ArcadePanel.Coin3;
        if (r.Held(Hotkey.ArcadeCoin4, k, _anyPads, false)) b |= ArcadePanel.Coin4;
        if (r.Held(Hotkey.VsService, k, _anyPads, false)) b |= ArcadePanel.Service;
        if (r.Held(Hotkey.ArcadeTest, k, _anyPads, false)) b |= ArcadePanel.Test;
        if (r.Held(Hotkey.ArcadeTilt, k, _anyPads, false)) b |= ArcadePanel.Tilt;
        s.Panel.Hold(b);
    }

    /// <summary>Polls the controllers and returns each connected one's active elements (index = <see cref="IPadBackend.Connected"/>).</summary>
    PadDevice[] PollPads(InputResolver r, bool padsAllowed)
    {
        if (padsAllowed) Devices.Poll();
        var devs = Devices.Connected;
        if (_masks.Length < devs.Length) _masks = new ulong[devs.Length * 2];
        ulong any = 0;
        for (int i = 0; i < devs.Length; i++)
        {
            ulong m = padsAllowed && devs[i].Connected ? devs[i].State.Active(r.Threshold) : 0;
            _masks[i] = m;
            any |= m;
        }
        _anyPads = any;
        return devs;
    }

    void EnsureAssignment(InputResolver r, PadDevice[] devs)
    {
        int ver = Devices.Version;
        if (ver == _assignVer && ReferenceEquals(r, _assignRes) && ReferenceEquals(devs, _assignDevs)) return;
        var infos = new PadInfo[devs.Length];
        for (int i = 0; i < devs.Length; i++) infos[i] = devs[i].Info;
        _assign = PadAssigner.Assign(infos, r.Map);
        _assignVer = ver; _assignRes = r; _assignDevs = devs;
        Devices.ShowPlayers(devs, _assign, r.Map.PlayerLights); // PlayStation light bars: the player colour
    }

    /// <summary>
    /// Fills the frame sampler: pads 1-4 and their turbo buttons from the bindings, microphone, Power Pad key grid (fixed keys
    /// 1-4 / Q-R / A-F), the Arkanoid button (mouse button or player 1's A) and the Jissen Mahjong controller (player 1's
    /// bindings while it is plugged in). Aim / paddle position come from the mouse.
    /// </summary>
    public void Apply(InputSampler s, InputConfig cfg, bool mouseButton, ConsoleSystem system = ConsoleSystem.Nes)
    {
        var r = _res;
        _system = system;
        bool active = AppActive();
        bool familyKeyboard = system == ConsoleSystem.Nes && cfg.Expansion == ExpansionDevice.FamilyBasicKeyboard;
        _typing = familyKeyboard && KeyboardMode;
        var keys = Keys(active);
        bool powerPad = cfg.Port1 is PortDevice.PowerPadA or PortDevice.PowerPadB || cfg.Port2 is PortDevice.PowerPadA or PortDevice.PowerPadB
            || (system == ConsoleSystem.Nes && UsesMatKeys(cfg.Expansion));
        bool mahjong = system == ConsoleSystem.Nes && cfg.Expansion == ExpansionDevice.JissenMahjong;
        s.MahjongPlugged = mahjong;
        if (!mahjong) s.Mahjong = 0;
        var devs = PollPads(r, active || r.Background);
        EnsureAssignment(r, devs);
        int turbo = 0, p1 = 0;
        var dev = DeviceSink;
        for (int p = 0; p < InputMap.Players; p++)
        {
            ulong m = 0;
            foreach (int i in _assign[p]) if (i < devs.Length) m |= _masks[i];
            int v = r.Resolve(p, keys, m, powerPad, system);
            dev?.SetPad(p, DevicePadOf(r.ResolveRows(p, keys, m, powerPad, system))); // the player's light gun, mouse or paddle
            if (dev != null && (active || r.Background))
            {
                // the player's first pad's left stick and right trigger drive its paddles, dials, trackballs and pedals
                foreach (int i in _assign[p])
                {
                    if (i >= devs.Length || !devs[i].Connected) continue;
                    var st = devs[i].State;
                    dev.SetAnalog(p, st.LX, st.LY, st.RT);
                    break;
                }
            }
            if (p >= 4 && !(system is ConsoleSystem.SuperNes or ConsoleSystem.MegaDrive or ConsoleSystem.PlayStation || Platforms.IsPlugin(system)))
            {
                // players 5-8: the multitaps in the core's layout (DeviceSampler.Fill puts them where it says; netplay and scripts too)
                dev?.SetPort(p, (uint)InputResolver.Clean(v, system));
                continue;
            }
            if (system == ConsoleSystem.PcEngine)
            {
                // the PC Engine's 16-bit pads (InputSampler.WidePads: players 1-4 in frame bytes 0-7; EmulatorHost.ForCore)
                int c = InputResolver.Clean(v, system);
                switch (p) { case 0: s.Pad1 = c; break; case 1: s.Pad2 = c; break; case 2: s.Pad3 = c; break; default: s.Pad4 = c; break; }
                continue;
            }
            if (system == ConsoleSystem.PlayStation)
            {
                // the PlayStation's pads and sticks (InputSampler.Ps1Pads; EmulatorHost.ForCore): pads 1-2 with their sticks, pads
                // 3-8 (on multitaps) as buttons only, through the device sampler (DeviceSampler.Fill: the layout's ports)
                // (a controller element bound to a stick row moves the stick only: the d-pad rows share the left stick by default;
                // the same for pads 3-8, as on Android)
                int c = InputResolver.Clean(r.Resolve(p, keys, m & ~r.Ps1StickElems(p), powerPad, system), system);
                if (p > 1) { dev?.SetPort(p, (uint)c & InputSampler.Ps1MultitapMask); continue; }
                int sticks = Ps1Sticks(r, p, keys, m, devs);
                if (p == 0) { s.Pad1 = c & 0x1FFFF; s.Pad3 = sticks; }
                else { s.Pad2 = c & 0x1FFFF; s.Pad4 = sticks; }
                continue;
            }
            if (system == ConsoleSystem.Nintendo64)
            {
                // the Nintendo 64's pads (InputSampler.WidePads: pads 1-2 in frame bytes 0-3, their sticks in 4-7; pads 3-4 and
                // their sticks in N64Pads34, which EmulatorHost.ForCore puts in bytes 12-19). The stick follows the left stick's
                // rows as an analog stick (an element bound to them presses nothing else); the C buttons are the right stick's rows
                int c = InputResolver.Clean(r.Resolve(p, keys, m & ~r.Ps1StickElems(p, leftOnly: true), powerPad, system), system) & 0x3FFF;
                int st = Ps1Sticks(r, p, keys, m, devs);
                int stick = (st & 0xFF) | (-(sbyte)(st >> 8) & 0xFF) << 8; // the N64's stick: up is positive
                if (stick >> 8 == 0x80) stick = (stick & 0xFF) | 0x7F00; // -(-128) is 127
                switch (p)
                {
                    case 0: s.Pad1 = c; s.Pad3 = stick; break;
                    case 1: s.Pad2 = c; s.Pad4 = stick; break;
                    default: Interlocked.Exchange(ref N64Pads34[p - 2], c | stick << 16); break;
                }
                continue;
            }
            if (system is ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance or ConsoleSystem.MegaDrive or ConsoleSystem.VirtualBoy or ConsoleSystem.Saturn || Platforms.IsPlugin(system))
            {
                // the core's own frame bytes (EmulatorHost.ForCore): Super NES, Mega Drive and Saturn pads 1-2 in bytes 0-1 / 2-3 (a plugin
                // platform's players 1-2 as standard-controller masks, EmulatorHost.PluginFrame), the
                // GBA's and the Virtual Boy's pad in bytes 0-1
                int c = InputResolver.Clean(v, system);
                if (p == 0) { s.Pad1 = c & 0xFF; s.Pad2 = c >> 8; }
                else if (p == 1 && system is not (ConsoleSystem.GameBoyAdvance or ConsoleSystem.VirtualBoy)) { s.Pad3 = c & 0xFF; s.Pad4 = c >> 8; }
                else if (p == 1) s.Pad3 = s.Pad4 = 0;
                else dev?.SetPort(p, (uint)c); // players 3 and 4 on a multitap (the core's layout says where; DeviceSampler.Fill)
                continue;
            }
            if (p == 0 && mahjong)
            {
                // the Jissen Mahjong controller takes player 1's bindings (its own rows); pad 1 is left alone
                s.Mahjong = InputResolver.MahjongButtons(r.ResolveRows(0, keys, m, powerPad, JissenMahjong.SetupId));
                v = 0;
            }
            if (p == 0) p1 = v;
            byte b = InputResolver.Clean(v);
            switch (p) { case 0: s.Pad1 = b; break; case 1: s.Pad2 = b; break; case 2: s.Pad3 = b; break; default: s.Pad4 = b; break; }
            if ((v & InputResolver.TurboABit) != 0) turbo |= PortInput.TurboA << (2 * p);
            if ((v & InputResolver.TurboBBit) != 0) turbo |= PortInput.TurboB << (2 * p);
        }
        s.WidePads = system is ConsoleSystem.PcEngine or ConsoleSystem.Nintendo64;
        s.Ps1Pads = system == ConsoleSystem.PlayStation;
        if (s.WidePads || s.Ps1Pads) return;
        s.Turbo = turbo;
        // the Pokémon Mini's shock sensor travels as the microphone flag (EmulatorHost.ForCore); the Famicom's microphone otherwise
        s.Mic = r.Held(system == ConsoleSystem.PokemonMini ? Hotkey.PokemonMiniShake : Hotkey.Microphone, keys, _anyPads, powerPad);
        int pad = 0;
        if (active && powerPad && !_typing)
            for (int i = 0; i < 12; i++) if (_platform.Keys.Down(Vk.PowerPadKeys[i])) pad |= 1 << i;
        s.PowerPad = pad;
        bool vaus = cfg.Port1 == PortDevice.Arkanoid || cfg.Port2 == PortDevice.Arkanoid || cfg.Expansion == ExpansionDevice.ArkanoidFamicom;
        s.PaddleButton = mouseButton || (vaus && (p1 & Controller.A) != 0);
        s.FamilyKeyboard = familyKeyboard;
        Span<int> held = stackalloc int[16];
        int n = _typing && active ? FamilyKeyboardKeys.Held(_platform.Keys, held) : 0;
        s.SetFamilyKeys(held[..n]);
    }

    /// <summary>
    /// A PlayStation player's sticks, packed as <see cref="InputSampler.Ps1Pads"/> wants them (left X, Y, right X, Y: signed
    /// bytes, up and left negative): a stick row held by a key or a controller button pushes its stick all the way; a row bound
    /// to a stick or trigger direction moves it as far as the controller's stick is moved (<see cref="InputResolver.AxisAmount"/>).
    /// </summary>
    int Ps1Sticks(InputResolver r, int p, KeyReader? keys, ulong padElems, PadDevice[] devs)
    {
        long held = r.ResolveRows(p, keys, padElems & ((1UL << PadElem.AxisBase) - 1), false, ConsoleSystem.PlayStation);
        int Amount(NesButton row)
        {
            if ((held >> (int)row & 1) != 0) return 127;
            int best = 0;
            foreach (int i in _assign[p])
                if (i < devs.Length && devs[i].Connected) best = Math.Max(best, r.AxisAmount(p, row, devs[i].State));
            return best * 127 / 32767;
        }
        int packed = 0;
        for (int a = 0; a < 4; a++)
        {
            // rows in pairs per axis: left stick Up / Down, Left / Right, then the right stick's
            var neg = a switch { 0 => NesButton.PsLStickLeft, 1 => NesButton.PsLStickUp, 2 => NesButton.PsRStickLeft, _ => NesButton.PsRStickUp };
            var pos = a switch { 0 => NesButton.PsLStickRight, 1 => NesButton.PsLStickDown, 2 => NesButton.PsRStickRight, _ => NesButton.PsRStickDown };
            int value = Math.Clamp(Amount(pos) - Amount(neg), -128, 127);
            packed |= (value & 0xFF) << (8 * a);
        }
        return packed;
    }

    /// <summary>The Famicom expansion devices whose buttons are the Power Pad's key grid (the Family Trainer mat, the punching bag's
    /// sensors on 1-8, the Party Tap's buttons on 1-6).</summary>
    public static bool UsesMatKeys(ExpansionDevice e) => e is ExpansionDevice.FamilyTrainer or ExpansionDevice.ExcitingBoxing or ExpansionDevice.PartyTap;

    /// <summary>The Nintendo 64's pads 3 and 4 (<see cref="Apply"/>): the 14 buttons (Nintendo64.PadButtons) in bits 0-13, the
    /// stick's X in bits 16-23 and Y in 24-31 (signed, up positive). Read by the emulation thread (EmulatorHost.ForCore).</summary>
    public readonly int[] N64Pads34 = new int[2];

    /// <summary>Where <see cref="Apply"/> puts each player's device actions and the pads of players 3 and 4 on the consoles with
    /// two-byte pads (a multitap), or null. Set by the host.</summary>
    public DeviceSampler? DeviceSink { get; set; }

    /// <summary>The device actions of a player's held rows (<see cref="InputResolver.ResolveRows"/>): the d-pad moves, B (the Super
    /// NES B) fires, A is the second button, Y / X the third and fourth, Start, Select shoots off the screen.</summary>
    public static DevicePad DevicePadOf(long rows)
    {
        bool R(NesButton b) => (rows >> (int)b & 1) != 0;
        var d = DevicePad.None;
        if (R(NesButton.Up)) d |= DevicePad.Up;
        if (R(NesButton.Down)) d |= DevicePad.Down;
        if (R(NesButton.Left)) d |= DevicePad.Left;
        if (R(NesButton.Right)) d |= DevicePad.Right;
        if (R(NesButton.B) || R(NesButton.SnesB)) d |= DevicePad.Fire;
        if (R(NesButton.A) || R(NesButton.SnesA)) d |= DevicePad.Second;
        if (R(NesButton.SnesY)) d |= DevicePad.Third;
        if (R(NesButton.SnesX)) d |= DevicePad.Fourth;
        if (R(NesButton.Start)) d |= DevicePad.Start;
        if (R(NesButton.Select)) d |= DevicePad.OffScreen;
        return d;
    }

    /// <summary>Emulation thread, after <see cref="Apply"/>: the state of the first connected controller that drives player 1
    /// (tilt with a stick). False when player 1 has no controller.</summary>
    public bool Player1Pad(out PadState state)
    {
        var devs = _assignDevs;
        foreach (int i in _assign[0])
            if (i < devs.Length && devs[i].Connected) { state = devs[i].State; return true; }
        state = default;
        return false;
    }

    /// <summary>Emulation thread: turns the motors of the controllers driving player 1 on (a medium rumble) or off (the Pokémon
    /// Mini's rumble motor). Nothing in test runs (<see cref="IPadBackend.AllowOutput"/>). False when none can rumble.</summary>
    public bool RumblePlayer1(bool on) => RumblePlayer(0, on);

    /// <summary>Emulation thread: the motors of the controllers driving <paramref name="player"/> on (a medium rumble) or off (a
    /// Nintendo 64 Rumble Pak's motor). Nothing in test runs. False when none can rumble.</summary>
    public bool RumblePlayer(int player, bool on)
    {
        if (!Devices.AllowOutput || (uint)player >= (uint)_assign.Length) return false;
        var devs = _assignDevs;
        bool any = false;
        foreach (int i in _assign[player])
            if (i < devs.Length && devs[i].Connected) any |= Devices.Rumble(devs[i], on ? 0.55f : 0, on ? 0.35f : 0);
        return any;
    }

    /// <summary>Player 1's controller's motion sensors, if a controller driving player 1 sends them (PlayStation pads).</summary>
    public bool Player1Motion(out PadMotion motion)
    {
        var devs = _assignDevs;
        foreach (int i in _assign[0])
            if (i < devs.Length && devs[i].Connected && devs[i].Motion.Valid) { motion = devs[i].Motion; return true; }
        motion = default;
        return false;
    }

    /// <summary>UI thread: controller hotkeys that were just pressed (bit = <see cref="Hotkey"/>). Polls the controllers itself so
    /// it also works while paused.</summary>
    public UInt128 PollPadHotkeys()
    {
        var r = _res;
        bool allowed = AppActive() || r.Background;
        if (allowed) Devices.Poll();
        ulong now = 0;
        if (allowed)
            foreach (var d in Devices.Connected) if (d.Connected) now |= d.State.Active(r.Threshold);
        UInt128 fired = r.PadEdges(_hotPrev, now);
        // the shoulder roles' save / load state (InputResolver.Shoulders): on the press of a free shoulder button
        var sh = r.Shoulders(_system);
        if ((now & ~_hotPrev & sh.Save) != 0) fired |= UInt128.One << (int)Hotkey.SaveState;
        if ((now & ~_hotPrev & sh.Load) != 0) fired |= UInt128.One << (int)Hotkey.LoadState;
        _hotPrev = now;
        return fired;
    }

    /// <summary>Players a controller drives under a map (UI: status messages, dialog), 0-based; empty if none.</summary>
    public List<int> PlayersOf(PadDevice d, InputMap map)
    {
        var devs = Devices.Connected;
        var a = PadAssigner.Assign(devs.Select(x => x.Info).ToList(), map);
        int idx = Array.IndexOf(devs, d);
        var res = new List<int>();
        for (int p = 0; p < InputMap.Players; p++) if (idx >= 0 && a[p].Contains(idx)) res.Add(p);
        return res;
    }
}
