# HUD icons

64 px white PNGs, tinted in the HUD and embedded in the DLL.

- `timer`, `sports_hockey`, `swap_horiz`, `military_tech`, `lightbulb`, `thumb_up`: [Material Symbols](https://github.com/google/material-design-icons) (Sharp, filled), [Apache License 2.0](../../licenses/Apache-2.0.txt), by Google. Puck's own UI uses the same family (`close`, `check`, `info`, `warning`).
- `gate`, `cone`: drawn for this mod to match the gate and cone markers on the ice.
- `b_*` (the course builder's buttons and tabs): drawn for this mod.

Sources are in `src/`. Re-render with:

```sh
for f in src/*.svg; do sed 's/<svg /<svg fill="#ffffff" /' "$f" > /tmp/i.svg; rsvg-convert -w 64 -h 64 /tmp/i.svg -o "$(basename "$f" .svg).png"; done
```
