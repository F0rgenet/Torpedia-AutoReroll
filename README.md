# Auto Reroll

A Torpedia mod that adds a second button beside the new game's Randomize, for rolling a starting sailor with
purpose: pick what you want, and the mod keeps rolling the game's own sailors until one matches. The game's
generator is left alone — this only rolls what the game would have offered anyway, faster.

## Using it

On the new game crew screen, the hand-painted loop button sits beside the game's Randomize button. Clicking it
opens the filter panel above the crew card:

- **Skill minimums** — every skill starts at "any". Click the level box to ask for a higher starting level
  (`3+` means *at least 3*), right-click to lower it back. Skills left at "any" stay random. Hovering a skill's
  name shows the game's own description of it.
- **Positive and negative traits** — the rolled traits in two grids, as the game splits them. A grey chip is
  left to chance; click once to ask for the trait (green), again for its absence (red), and once more to hand it
  back to chance. Right-click clears a chip. The chips' tips carry the game's own trait descriptions.
- **Extras** (a setting, off by default) — a second column beside the skills and traits, with the sailor's gender
  and the tastes: what the sailor must be dealt to like and to dislike, each from a drop-down of the game's
  ingredients. The game deals the liked taste fairly over every ingredient and the disliked one over every
  ingredient but the liked one — a sailor never likes and dislikes the same thing — and each drop-down here hides
  the other's ask to match.
- **Expected rolls** — a live estimate of how many rolls your ask should take, worked out from the game's own
  hire curve, speciality chance, trait rules, taste dealing and gender list: green up to a million rolls, yellow
  up to a hundred million, red beyond, and an infinity past a hundred billion, which is where an ask stops being
  worth rolling. If your ask cannot come up at all (conflicting traits, more traits than a sailor can hold, a
  level above what the coast rolls at start, a taste asked for on both sides of one ingredient), the panel says so
  instead of a number.
- **Roll until match** starts the search; the crew card flickers through candidates until one matches, the game's
  own soft toast sound says so, and the panel reports how many rolls it took. There is no roll cap — rolls are
  quick, and **Stop** cancels whenever you say so. **Reset** clears every filter.

Closing the panel — the cross, the toggle button, or a click anywhere outside it — stops the search, and so does
leaving the crew screen; nothing keeps rolling behind your back.

## Settings

Settings → Mod settings carries the mod's two rows, applied the moment you move them, without Apply:

- **Roll speed, ms per frame** — how long each frame spends rolling while the search runs. More rolls per frame
  find a sailor sooner; fewer keep the screen calmer.
- **Extra filter column: gender and tastes** — the panel's second column with those two asks.

The estimate is 1 divided by the odds of one roll matching. A top-level skill is rare by the game's design: the
speciality rule gives one skill of the fourteen a chance to reach level 5, so asking for several level 5 skills
is the red zone. Lower asks land in green.

## Installing

Players: unzip the release into `Documents\My Games\Torpedia\Mods`, so that the folder `AutoReroll` with
`mod.toml` in it sits there, then restart the game through TorpediaML.exe and enable the mod in the mod list.

Building from source: run `scripts\build.cmd` (or `build.cmd -Check` to also check the DLL, mod.toml and the zip
against the game's assemblies without starting the game), then `scripts\install.cmd` to copy the built mod into
your Mods folder. The button's infinity icon ships as `mod\assets\AutoRerollIcon.png`, produced from the sketch in
`assets-src\` by `scripts\make-icon.ps1` if you want to redraw it.

## How it works

Two Harmony postfixes on the game's crew screen: one draws the button beside Randomize, the other opens the
panel and ticks the search a few milliseconds a frame, calling the game's own `Persona.CreateNewPersona` and
keeping the first sailor that matches everything you asked. The estimate is exact maths over the game's numbers:
the hire curve integrated per level for the skill roll, and a small dynamic program over the trait conflicts for
the trait roll, with the speciality boost taken in exactly.

This mod needs [TorpediaML](https://github.com/TorpediaML/TorpediaML). It holds no settings of its own.

## License

MIT, see [LICENSE](LICENSE).
