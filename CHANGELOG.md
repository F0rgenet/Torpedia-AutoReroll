# Changelog

The notes of a version here are its release notes.

## [0.1.0] - 2026-12-27

First release.

### Added

- An auto-reroll button beside the new game's Randomize, with a panel that asks for starting skill levels
  ("at least N" per skill, "any" for skills left to chance), for traits split into positives and negatives that
  must or must not be on the sailor, and — on a setting — for the sailor's gender and tastes, each taste from a
  drop-down that hides the one the other ask already holds, as the game's own dealing would.
- An expected-roll count for the ask, coloured green up to a million rolls, yellow up to a hundred million, red
  beyond and an infinity past a hundred billion, worked out exactly from the game's own hire curve, speciality
  chance, trait rules, taste dealing and gender list — with a plain reason instead of a number when the ask
  cannot come up at all.
- A search that rolls the game's own sailors a few milliseconds a frame until one matches, uncapped, with a
  running count, Stop, Reset, the game's own soft toast sound on a match — and every way of closing the panel, or
  leaving the crew screen, stops it.
- Two settings, applied as they are moved: the roll speed in milliseconds per frame, and the panel's extra filter
  column with the gender and taste asks.
