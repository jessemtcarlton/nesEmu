# Emulated keyboards: sources

The keyboard layer (`src/NesCore/Systems/InputKeyboard.cs`, `HidKeys.cs`, `src/NesCore/Keyboard*.cs`, the desktop's
`HidKeyboard.cs` and capture mode, Android's `KeyboardOverlayView` and `AndroidKeys`) is BeamRacer's own design. It was written
from public documentation only; no emulator's keyboard code was read.

| Topic | Source |
|---|---|
| Neutral key numbering | USB HID Usage Tables 1.4, chapter 10 "Keyboard/Keypad Page (0x07)" (usb.org): the usage ids in `HidKeys` |
| Windows: positions | Microsoft "Keyboard Input" / "About Keyboard Input" (learn.microsoft.com): scan codes (set 1, extended `E0` keys), `MapVirtualKeyEx` with `MAPVK_VSC_TO_VK_EX`, `GetAsyncKeyState`; the HID-to-set-1 table follows the "USB HID to PS/2 Scan Code Translation Table" published by Microsoft (Windows Platform Design Notes, keyboard scan code specification) |
| Windows: IME | Microsoft documentation of `ImmAssociateContextEx` (`IACE_DEFAULT`) and `WM_SYSCOMMAND` / `SC_KEYMENU` |
| Android: keys | Android developer reference for `KeyEvent` key codes, `InputDevice.getKeyboardType` and "Key Layout Files" (source.android.com: physical keys are mapped to key codes by position through `.kl` files) |
| Typing text | Each machine's own key legends, from its user manual (the core declares which characters each key types, plain and shifted) |

Design notes (why it works this way):

- The keyboard is part of the per-frame input (bytes 12-29 of the 32-byte `InputFrame`), so movies, netplay, rewind and run-ahead
  replay it like pad buttons. Typing (paste, `input.type` in Lua, symbolic mode) is turned into key presses before the frame is
  sealed, at a rate the machine's keyboard scan sees (hold 2 frames, release 2, 10 after a newline): the core never learns that
  text was typed.
- Default bindings are by position (`KeyboardKey.Host`, `Host2`), so a key sits where the machine's key sits, whatever the PC's
  language. Symbolic mode maps characters instead (`KeyboardKey.Chars` / `ShiftChars`, `InputKeyboard.Plan`).
- Modifiers on touch screens are sticky (`KeyRole`): one finger can type a shifted character.
