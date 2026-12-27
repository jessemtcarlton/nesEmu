# Virtual Boy core

The Virtual Boy is `VbCore.Vb` (`src/VbCore`): the NEC V810 CPU, the VIP (video), the VSU (sound), the game pak and the pad,
written from public documents only. Sources and provenance: [`docs/cleanroom/VBCORE.md`](../../cleanroom/VBCORE.md). General
method: [`../how-we-build-cores.md`](../how-we-build-cores.md).

![Virtual Boy core: the V810 on a 27-bit bus with the VIP, VSU, hardware registers, work RAM and the game pak; IStereoCore hands both eyes to the host's stereo views](../img/diagrams/core-vb.png)

Diagram source: [`diagrams/core-vb.txt`](../diagrams/core-vb.txt), drawn from `src/VbCore/Vb.cs`, `Vb.Core.cs`, `Vb.Memory.cs`,
`Vb.Io.cs`, `V810*.cs`, `Vip*.cs`, `Vsu.cs` and `src/NesCore/Display/StereoComposer.cs`.

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `V810` (`V810*.cs`) | 32-bit RISC at 20 MHz (`Vb.CpuClock`), with the floating-point and bit-string instructions |
| Bus | `Vb.Memory.cs` | 27 bits; the upper 5 address bits are ignored. VIP 0, VSU 1, hardware 2, game pak expansion 4, work RAM 5 (64 KB), game pak RAM 6, game pak ROM 7. The game pak's 16-bit bus pays the wait controller's waits per transfer |
| Video | `Vip`, `Vip.Draw.cs`, `Vip.Display.cs` | 256 KB of video memory (four frame buffers, characters, maps, worlds, objects); each eye's picture is 384 x 224 |
| Sound | `Vsu` | five wave channels (32-sample, 6-bit waveforms; channel 5 with sweep and modulation) and a noise channel, stereo, run in steps of 480 CPU cycles |
| Hardware | `Vb.Io.cs` | the 20 µs timer, the game pad read (16 bits), the link port (no partner), the wait control |
| Host side | `Vb.Core.cs` | `ICartridgeCore` and `IStereoCore`: `EyePicture(left / right)` feeds the host's stereo views (`StereoView`: anaglyph, left eye only, side by side, cross-eye) and the VR feed |
