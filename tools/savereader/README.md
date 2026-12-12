# savereader

Reads an I Am Setsuna save slot offline and writes a plain-text report. The game doesn't need to be running.

```
dotnet run --project tools\savereader -- [save.dat] [report.txt] [--params <dir>]
```

- `save.dat`: defaults to `%APPDATA%\Steam\CODEX\441830\remote\setsuna00.dat`. Other slots are `setsunaNN.dat`.
  The file is opened read-only with sharing, so it is never written, moved or locked.
- `report.txt`: defaults to `E:\modgames\setsuna\save_report.txt`. The tool won't write to `setsuna_save.txt`,
  which is the mod's in-game dump, or to any `.dat` file.
- `--params`: the parameter files extracted from `parameter.cpk` by `tools\cpk.py`. The default is the
  repo's `research\params`, which is gitignored game data.

The exit code is 0 when the save's checksum is OK, 1 on a checksum mismatch, and 2 on a usage error.

## What's in the report

The report follows the mod's Control F11 dump (`src/SetsunaAccess/SaveDump.cs`), section by section:

- play time, gold, story progress and place
- the active party and all party members
- for each character: level, EXP, HP and MP, base stats, weapon, talisman, spritnite slots and techs, including combos
- the inventory by type, with counts and Flux
- the raw story flags and variables

It adds a few things for planning loadouts:
- For each character, a count of slot types and the levels at which more slots open or turn into "either" slots.
- A catalogue of every spritnite you own, giving:
  - its description
  - whether it's a command or support spritnite
  - who can equip it
  - any level requirement
  - its own Flux effect
  - for each copy, who has it equipped and in which slot, and the Flux it has gained
- Weapon upgrades, and who is wearing each weapon or talisman.
- Battle records, options, and the load-screen header.

## How it decodes (all from the decompiled game)

- **Save** (`SaveDataManager`): a 192-byte plain header (`Header.Make`), then AES-128-CBC with PKCS7 over the
  rest. The key is `Ao2gH1hHIZo29kid` and the IV is `w6S7PEvZBz7kxOYv`. The plaintext ends with an MD5 of
  itself, computed with those 16 bytes zeroed. The body is read in the exact order of `Load(ref byte[])`.
  `BraveStoryData` (the encyclopedia) has array lengths that depend on the parameter tables. Its block is
  skipped, and everything after it, which has a fixed size, is read from the end.
- **Names** (`ParameterManager`): the parameter files are AES with key `8xTD|EgD|b?07QDj` and IV
  `/]s@*CxLzM!9Qd%(`. Records are read with the game's own `Marshal*` struct layouts (`GameStructs.cs`). Text
  comes from the matching `*Message` file by record index: JP and EN pairs of UTF-16, of which the English is used.
- **Techs** repeat `CharacterParameter.UpdateCommandSkill` and `UpdateCoopSkill`.
- **Flux**:
  - On a command spritnite, the values are `SublimationData` ids.
  - On a support spritnite, they are the unique ids of the support spritnites whose effect was copied
    (`BattleManager.PassiveSublimate`).
  - On a weapon, they are attack, defense, magic attack and magic defense upgrades.

## Not decoded

- The encyclopedia flags (`BraveStoryData`) and the shining-point respawn timers. The game discards the timers on load too.
- The shop sell counts and the menu sort orders. Both are read past, not reported.
