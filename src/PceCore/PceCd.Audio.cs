using NesCore.Media;

namespace PceCore;

// CD-DA: the drive plays the disc's audio sectors (588 stereo frames of 16 bits at 44.1 kHz each) from where a search left it to
// the end the play command gave, once or over and over; 1805h / 1806h read back the sample going out. The fader (180Fh) fades the
// CD-DA or the ADPCM out over 6 or 2.5 seconds. Both are added to the PSG in the console's mixer.
public sealed partial class PceCd
{
    /// <summary>The CD-DA player's state.</summary>
    public enum CddaState : byte { Off, Playing, Paused }

    CddaState _cdda;
    int _cddaLba, _cddaStart, _cddaEnd;
    /// <summary>The play command's mode: 1 = repeat, 2 = interrupt at the end, 0 and 3 = once (unverified).</summary>
    int _cddaMode;
    readonly short[] _cddaSamples = new short[1176];
    int _cddaIndex;
    long _cddaAcc;
    short _sampleL, _sampleR;
    // the fader: 180Fh, and the volume it has reached
    byte _fader;
    float _faderVolume = 1;

    /// <summary>Loudness of full-scale CD-DA and ADPCM against the PSG's (one channel at full volume is 0.25) (unverified).</summary>
    const float CddaGain = 0.55f, AdpcmGain = 0.5f;

    /// <summary>The CD-DA's state (tests, the debugger).</summary>
    public CddaState Cdda => _cdda;
    /// <summary>The sector the CD-DA plays now.</summary>
    public int CddaLba => _cddaLba;

    void ResetAudio()
    {
        _cdda = CddaState.Off; _cddaLba = _cddaStart = _cddaEnd = 0; _cddaMode = 0;
        Array.Clear(_cddaSamples); _cddaIndex = 1176; _cddaAcc = 0; _sampleL = _sampleR = 0;
        _fader = 0; _faderVolume = 1;
    }

    /// <summary>The play command: from the searched place to <paramref name="end"/> in <paramref name="mode"/>.</summary>
    void StartPlay(int end, int mode)
    {
        _cddaMode = mode;
        _cddaEnd = end > _cddaStart ? end : Disc.LeadOut;
        if (_cdda == CddaState.Off && _cddaLba < _cddaStart) _cddaLba = _cddaStart;
        _cdda = CddaState.Playing;
    }

    void AdvanceCdda(int masterClocks)
    {
        if (_cdda != CddaState.Playing) return;
        _cddaAcc += (long)masterClocks * 44100;
        while (_cddaAcc >= MasterHz)
        {
            _cddaAcc -= MasterHz;
            if (_cddaIndex >= 1176)
            {
                if (_cddaLba >= _cddaEnd)
                {
                    if (_cddaMode == 1) _cddaLba = _cddaStart;
                    else
                    {
                        _cdda = CddaState.Off;
                        _sampleL = _sampleR = 0;
                        if (_cddaMode == 2) SetFlag(IrqTransferDone, true); // (unverified)
                        return;
                    }
                }
                LoadCddaSector();
            }
            _sampleL = _cddaSamples[_cddaIndex];
            _sampleR = _cddaSamples[_cddaIndex + 1];
            _cddaIndex += 2;
        }
    }

    void LoadCddaSector()
    {
        Span<byte> raw = stackalloc byte[CdImage.RawSectorSize];
        var t = Disc.TrackAt(_cddaLba);
        if (t is { IsData: false } && Disc.ReadRaw(_cddaLba, raw)) CdImage.Samples(raw, _cddaSamples);
        else Array.Clear(_cddaSamples); // a data sector plays as silence
        _cddaLba++;
        _headLba = _cddaLba;
        _cddaIndex = 0;
    }

    /// <summary>180Fh: bit 3 starts a fade, bit 1 fades the ADPCM (else the CD-DA), bit 2 takes 2.5 s (else 6 s); 0 cancels.</summary>
    void SetFader(byte v)
    {
        _fader = v;
        if ((v & 0x08) == 0) _faderVolume = 1;
    }

    /// <summary>Adds the CD-DA and the ADPCM to a mixed sample (at <see cref="Pce.MixRate"/>).</summary>
    internal void MixSample(ref float left, ref float right)
    {
        float cd = 1, ad = 1;
        if ((_fader & 0x08) != 0)
        {
            float seconds = (_fader & 0x04) != 0 ? 2.5f : 6f;
            _faderVolume = Math.Max(0, _faderVolume - 1f / (seconds * (float)Pce.MixRate));
            if ((_fader & 0x02) != 0) ad = _faderVolume; else cd = _faderVolume;
        }
        if (_cdda == CddaState.Playing)
        {
            left += _sampleL * (CddaGain / 32768f) * cd;
            right += _sampleR * (CddaGain / 32768f) * cd;
        }
        if (_adpcmPlaying || _adpcmSample != 0)
        {
            float a = _adpcmSample * (AdpcmGain / 2048f) * ad;
            left += a; right += a;
        }
    }
}
