using NesCore;
using NesCore.Media;

namespace CommodoreCore;

// The disk mechanism behind VIA 2. The disk turns at 300 rpm, 200 000 drive cycles a revolution; the track under the head passes
// at its own length (a track of n GCR bytes gives 8n bits a revolution), counted with an integer accumulator so the bit rate is
// exact over time. The head reads one bit per bit cell into a 10-bit shift register: ten 1 bits in a row are SYNC (PB7 low, the
// bit counter held at 0); otherwise every 8th bit the byte goes to port A and BYTE READY pulses (CA1, and the CPU's SO pin while
// SOE is high, which is how the DOS's "BVC *" loops wait for bytes). In write mode (CB2 low) the shift register is loaded from
// port A at every byte boundary and its bits are written under the head. The stepper's two phase bits move the head a half
// track per phase step (up when the phase goes +1, down when it goes -1).
//
// State: the current track's GCR (one revolution, at most 8 KB), the head, the rotation and the shift registers are saved; the
// other tracks are a cache rebuilt from the image, and the image (with its overlay of written sectors, saved by the MediaBay
// before the drive) is the disk. Only the track under the head can hold unsaved writes: it goes back to the image when the head
// leaves it, the motor stops, a second passes without writing, or the machine calls Flush.
public sealed partial class Drive1541
{
    const int CyclesPerRevolution = 200_000, FlushAfter = 1_000_000, DiskChangeCycles = 200_000;

    [NonState] MediaImage? _image;
    [NonState] GcrDisk? _disk;
    bool _writeProtected, _hasDisk;
    int _halfTrack = 36;
    readonly byte[] _track = new byte[Gcr.MaxTrackBytes];
    int _trackLength, _trackHalf = -1;
    bool _trackDirty;
    int _bitPos, _rotation;
    int _readShift, _bitCounter, _writeShift;
    bool _sync, _writing, _byteReadyLow;
    int _lastPhase, _idleSinceWrite, _diskChange;

    /// <summary>The head's position in half tracks (2 = track 1, 36 = track 18, 70 = track 35).</summary>
    public int HalfTrack => _halfTrack;

    /// <summary>Puts a disk in (null = empty): a D64, G64 or NIB. The drive's writes go back into the image through
    /// <see cref="MediaImage.Write(int, byte)"/> (its overlay); <paramref name="writeProtected"/> (the bay's
    /// <see cref="MediaBay.WriteProtected"/>) reads as a covered notch and the head writes nothing. The write-protect sensor sees
    /// the change for a moment, which is how the DOS notices a new disk.</summary>
    public void Insert(MediaImage? image, bool writeProtected)
    {
        Flush();
        Mount(image, writeProtected);
        _trackHalf = -1;
        LoadTrack();
        _diskChange = DiskChangeCycles;
    }

    /// <summary>After a state load: the disk the bay has now. The track under the head came with the state; the other tracks
    /// are rebuilt from the image (whose overlay the bay loaded).</summary>
    public void AfterStateLoad(MediaImage? image, bool writeProtected) => Mount(image, writeProtected);

    void Mount(MediaImage? image, bool writeProtected)
    {
        _image = image;
        _writeProtected = writeProtected || image is { ReadOnly: true };
        _disk = null;
        if (image != null)
        {
            try { _disk = GcrDisk.Load(image.Data); }
            catch (InvalidDataException) { _disk = null; } // not a 1541 disk: the drive sees no flux, as with a blank disk
        }
        _hasDisk = _disk != null;
    }

    /// <summary>Writes the track under the head back to the image if the head changed it (call before saving the overlay file or
    /// closing the game).</summary>
    public void Flush()
    {
        if (!_trackDirty) return;
        _trackDirty = false;
        _idleSinceWrite = 0;
        if (_disk == null || _image == null || _trackLength == 0 || _writeProtected) return;
        _disk.WriteBack(_trackHalf, _track.AsSpan(0, _trackLength), _image);
    }

    /// <summary>Brings the track under the head into <see cref="_track"/>, keeping the angle of the disk.</summary>
    void LoadTrack()
    {
        if (_trackHalf == _halfTrack) return;
        Flush();
        int oldBits = _trackLength * 8;
        var t = _disk?.Track(_halfTrack);
        _trackLength = t?.Length ?? 0;
        if (t != null) t.CopyTo(_track, 0);
        _trackHalf = _halfTrack;
        int bits = _trackLength * 8;
        _bitPos = bits == 0 || oldBits == 0 ? 0 : (int)((long)_bitPos * bits / oldBits) % bits;
    }

    void DiskCycle()
    {
        if (_byteReadyLow) { _byteReadyLow = false; Via2.SetCA1(true); }
        byte pb = PinsOut(Via2);
        int phase = pb & 3;
        if (phase != _lastPhase)
        {
            int d = (phase - _lastPhase) & 3;
            _lastPhase = phase;
            int h = _halfTrack + (d == 1 ? 1 : d == 3 ? -1 : 0);
            if (h >= GcrDisk.FirstHalfTrack && h <= GcrDisk.LastHalfTrack && h != _halfTrack) { _halfTrack = h; LoadTrack(); }
        }
        bool motor = (pb & 0x04) != 0;
        bool write = !Via2.CB2Out;
        if (write != _writing)
        {
            _writing = write;
            if (write) { _writeShift = Via2.PortAOut; _bitCounter = 0; }
        }
        if (_diskChange > 0) _diskChange--;
        bool protectedNow = _diskChange > 0 || (_hasDisk && _writeProtected);
        Via2.PortBIn = (byte)((protectedNow ? 0 : 0x10) | (_sync ? 0 : 0x80) | 0x6F);
        if (_trackDirty && !write && ++_idleSinceWrite >= FlushAfter) Flush();
        if (!motor)
        {
            if (_trackDirty) Flush();
            return;
        }
        int bitsPerRevolution = _trackLength > 0 ? _trackLength * 8 : Gcr.TrackCapacity[pb >> 5 & 3] * 8;
        _rotation += bitsPerRevolution;
        while (_rotation >= CyclesPerRevolution)
        {
            _rotation -= CyclesPerRevolution;
            BitCell(pb);
        }
    }

    /// <summary>One bit cell passes under the head.</summary>
    void BitCell(byte pb)
    {
        int bits = _trackLength * 8;
        int bit = 0;
        if (bits > 0)
        {
            if (_bitPos >= bits) _bitPos = 0;
            bit = _track[_bitPos >> 3] >> (7 - (_bitPos & 7)) & 1;
        }
        if (_writing)
        {
            if (_hasDisk && !_writeProtected)
            {
                if (bits == 0)
                {
                    // writing where there was no track: a fresh track at the bit rate the drive selected
                    _trackLength = Gcr.TrackCapacity[pb >> 5 & 3];
                    Array.Clear(_track, 0, _trackLength);
                    bits = _trackLength * 8;
                    _bitPos = 0;
                }
                int mask = 0x80 >> (_bitPos & 7);
                if ((_writeShift & 0x80) != 0) _track[_bitPos >> 3] |= (byte)mask;
                else _track[_bitPos >> 3] &= (byte)~mask;
                _trackDirty = true;
                _idleSinceWrite = 0;
            }
            _sync = false;
            _writeShift = (_writeShift << 1) & 0xFF;
            if (++_bitCounter == 8)
            {
                _bitCounter = 0;
                _writeShift = Via2.PortAOut;
                ByteReady();
            }
        }
        else
        {
            _readShift = (_readShift << 1 | bit) & 0x3FF;
            if (_readShift == 0x3FF) { _sync = true; _bitCounter = 0; }
            else
            {
                _sync = false;
                if (++_bitCounter == 8)
                {
                    _bitCounter = 0;
                    Via2.PortAIn = (byte)_readShift;
                    ByteReady();
                }
            }
        }
        if (bits > 0 && ++_bitPos >= bits) _bitPos = 0;
    }

    /// <summary>BYTE READY: a short low pulse on VIA 2's CA1 and, while SOE (CA2) is high, the CPU's SO pin (sets V).</summary>
    void ByteReady()
    {
        if (Via2.CA2Out) Cpu.SetOverflow();
        Via2.SetCA1(false);
        _byteReadyLow = true;
    }
}
