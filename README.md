# H3 Mod Loader

A Windows program that puts `.mustard` mods for **H3VR2** (Footlong) on a Quest 3 or Quest 3S, and shares mod packs with friends.

**This is unofficial.** RUST LTD., the maker of the game, didn't make it and doesn't support it.

## What it does

- **Packs**: choose mods, plug in the headset, press *Put on headset*. Later changes are copied by themselves.
- **Sharing**: friends paste your link and get the same pack. When you change it, theirs follows.
- **"Official" Unofficial Mods**: shows and installs the newest FootlongMods and mod packs by [STALKERLOVESONG](https://github.com/STALKERLOVESONG).
- **Check-up**: says in plain words what is wrong with the cable, the game or the mods.
- Nothing you had on the headset is deleted, unless you press *Uninstall* next to a mod. A mod that is switched off moves to another folder there.
- **[Gun Balance](gun-balance)**, an extra program: change what guns cost, their recoil, and how often they turn up.

There are **no guns and no game files** in this repository.

## Install

1. Download `H3ModLoader.exe` from [Releases](https://github.com/overseeringeyes/H3-Mod-Loader/releases/latest) and put it in a folder of its own.
2. Install [SideQuest](https://sidequestvr.com/setup-howto) for the USB connection, and turn on developer mode on the headset.
3. The game needs a mod loader. If you don't have one yet, see [H3Loader](https://github.com/STALKERLOVESONG/H3Loader).

Windows may warn you the first time, because the program isn't signed.

When a newer version is out, the program shows a button. It checks the file before it replaces itself.

## Playing together

- On the same Wi-Fi the link works right away. From different homes, use the same VPN (Tailscale or Radmin VPN) and turn it on before you copy the link.
- Keep the program open while friends join or update.
- Mods whose maker wrote "don't share" in them are never sent.

## Build it yourself

You need the .NET SDK, the .NET Framework 4.8 reference assemblies and a shell such as Git Bash:

```
sh build.sh
```
