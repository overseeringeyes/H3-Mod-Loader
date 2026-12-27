# Gun Balance

Change what `.mustard` guns, magazines and parts for **H3VR2** cost, their recoil and accuracy, and how often they turn up in levels. The mods themselves aren't touched. Unofficial, like the loader.

- A picture in every row, and a big one when you point at it.
- Sort by name, mod, cost, recoil, spread, rarity or your own changes: click a heading or use *Sort by*.
- Select one or more rows to change them together.
- Guns that spawn can come with one or two attachments. You choose how often.

**It is new and hasn't been tried much in the game.** To take it off, delete `GunBalance.dll` on the headset: `Android/data/com.rustltd.h3vr2/files/BepInEx/plugins/`.

## Install

1. Download `GunBalance.zip` from [Releases](https://github.com/overseeringeyes/H3-Mod-Loader/releases/latest).
2. Extract it in the folder where `H3ModLoader.exe` is. It makes `Tools\Gun Balance`, and the loader then has it under *Tools and check-up*.
3. Open it and press *Add other mods* to pick your `.mustard` files.
4. Plug in the headset, close H3VR2, press *Put on headset*.

## Pictures

The program shows these files from the folder of the `.mustard`, whichever it finds first:

- `picture <item id>.png` or `<item id>.png`
- `picture.png`, when that folder has only one mod in it

## Suggested prices

Put a file `suggested-prices.json` next to the program, and a button for it appears: `{ "item id": 2400, "another id": 950 }`

## Build it yourself

- `editor`: the window. `sh build.sh`, needs the same things as the loader. `game-prices.json` lists what the game's own items cost, so the program can show the original numbers.
- `mod`: the part on the headset. `build.sh` says which files from your own headset it needs. They aren't in this repository.
