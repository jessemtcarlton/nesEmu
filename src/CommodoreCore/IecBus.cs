namespace CommodoreCore;

/// <summary>
/// The Commodore serial (IEC) bus between the computer and its disk drives and printers: three open-collector lines, ATN, CLK
/// and DATA (SRQ is not used by the drives here). Every participant can only pull a line low ("true" in the protocol's words);
/// a line is high when nobody pulls it, so its level is the wired AND of everybody's outputs. Only the computer drives ATN. The
/// computer sets its three outputs (<see cref="ComputerAtn"/>, <see cref="ComputerClk"/>, <see cref="ComputerData"/>); each device
/// gets a slot from <see cref="Attach"/> and sets its pulls with <see cref="SetDevice"/>; everybody reads the resolved lines
/// (<see cref="AtnLow"/>, <see cref="ClkLow"/>, <see cref="DataLow"/>). The device pulls are state (a device rewrites its own every
/// cycle, so a loaded state is consistent at once).
/// </summary>
public sealed class IecBus
{
    /// <summary>The computer pulls ATN low (C64: CIA 2 PA3 = 1; VIC-20: VIA 1 PA7).</summary>
    public bool ComputerAtn;
    /// <summary>The computer pulls CLK low (C64: CIA 2 PA4 = 1; VIC-20: VIA 2 CA2).</summary>
    public bool ComputerClk;
    /// <summary>The computer pulls DATA low (C64: CIA 2 PA5 = 1; VIC-20: VIA 2 CB2).</summary>
    public bool ComputerData;

    int _slots, _clkPulls, _dataPulls;

    /// <summary>A new device slot (up to 8 devices); the device passes it to <see cref="SetDevice"/>.</summary>
    public int Attach()
    {
        if (_slots >= 8) throw new InvalidOperationException("The serial bus has 8 device slots");
        return _slots++;
    }

    /// <summary>A device's outputs: true pulls the line low.</summary>
    public void SetDevice(int slot, bool pullClk, bool pullData)
    {
        int bit = 1 << slot;
        _clkPulls = pullClk ? _clkPulls | bit : _clkPulls & ~bit;
        _dataPulls = pullData ? _dataPulls | bit : _dataPulls & ~bit;
    }

    /// <summary>ATN is low (asserted: the computer is sending a command).</summary>
    public bool AtnLow => ComputerAtn;
    /// <summary>CLK is low (somebody pulls it).</summary>
    public bool ClkLow => ComputerClk || _clkPulls != 0;
    /// <summary>DATA is low (somebody pulls it).</summary>
    public bool DataLow => ComputerData || _dataPulls != 0;

    /// <summary>CLK is low counting only the devices (what the computer reads when it releases its own output: the same line;
    /// for tests and debuggers).</summary>
    public bool DevicesPullClk => _clkPulls != 0;
    /// <summary>DATA is pulled by a device.</summary>
    public bool DevicesPullData => _dataPulls != 0;
}
