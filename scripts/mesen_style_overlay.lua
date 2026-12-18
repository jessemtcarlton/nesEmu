-- mesen_style_overlay.lua : a script written for Mesen / MesenCE, running unchanged in BeamRacer.
--
-- NOTE: the RAM addresses below ($0112 HP, $0111 max hearts, $077B invulnerability timer, $0330-$0335 enemy HP) are the
-- addresses from a user's script for *their* game. They mean nothing in other games (in Super Mario Bros. they are just
-- other variables), so change them to the addresses of the game you are playing.
--
-- Mesen API used: emu.read(address, emu.memType.nesMemory) reads CPU memory, emu.drawString(x, y, text, textColor, backColor)
-- draws in NES pixels, emu.addEventCallback(fn, emu.eventType.endFrame) runs fn after every frame (the drawing shows with that
-- frame). Mesen colours are 0xAARRGGBB with *inverted* alpha: 0xFFFFFF is opaque white, 0x80000000 is ~50% transparent black.

function drawOverlay()
  local hp = emu.read(0x0112, emu.memType.nesMemory)
  local maxHearts = emu.read(0x0111, emu.memType.nesMemory)
  local invuln = emu.read(0x077B, emu.memType.nesMemory)

  emu.drawString(8, 8, string.format("HP: %d | Max: %d | Invuln: %d", hp, maxHearts, invuln), 0xFFFFFF, 0x80000000)

  for i = 0, 5 do
    local enemyHp = emu.read(0x0330 + i, emu.memType.nesMemory)
    if enemyHp > 0 then
      emu.drawString(8, 20 + (i * 10), string.format("Enemy %d HP: %d", i + 1, enemyHp), 0xFF5555, 0x80000000)
    end
  end
end

emu.addEventCallback(drawOverlay, emu.eventType.endFrame)
