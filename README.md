# Big Walk VR Extras

Small add-on for CircuitLord's **Big Walk VR** (1.2.7 or newer). It hooks into the VR mod at runtime; nothing is replaced.

## Features
- **AUTO SPRINT** row in *Settings > Big Walk VR* (main menu and pause menu). When ON you sprint whenever the left joystick is pushed - no more clicking the left stick.
- **STICK CROUCH** row (HOLD / TOGGLE). Big Walk VR crouches while you hold the right stick down; TOGGLE makes one pull crouch and the next pull (or a jump) stand you up.
- **Right joystick click = sit / stand.** Toggles the sitting pose with a short haptic pulse. Physically crouching still sits you as before. (This replaces the VR mod's "recalibrate height" on right-stick click. To recenter, use the built in method for your VR headset, or see the config to keep recalibrate as a long press.)

Grip toggle is no longer part of this plugin: Big Walk VR 1.2.x has its own **GRAB MODE** (HOLD / TOGGLE) row.

## Install
**Mod manager (recommended):** install with r2modman / Thunderstore Mod Manager like any other Big Walk mod, then launch with *Start modded*.

**Manual:** drop `BigWalkVRExtras.dll` into `Big Walk\BepInEx\plugins\` (any subfolder is fine) of an install that already has Big Walk VR.

## Config
`BepInEx/config/blowntobytes.bigwalkvr.extras.cfg` (created on first launch):
- `AutoSprint`, `StickCrouchToggle` - same as the in-game rows. `StickCrouchThreshold` (0.7) is how far down the stick has to go in toggle mode.
- `RightStickClickSit` (true) - set false to get the original recalibrate-height click back.
- `HoldRightStickToRecalibrate` (false) - short click = sit/stand, holding the click for `HoldSeconds` (0.5) recalibrates height, so you keep both.

## Notes
Built against Big Walk VR 1.2.7. If a future VR mod update changes its internals the plugin logs an error and disables the affected feature instead of breaking the game.

## Building
`src/Plugin.cs` is the whole plugin. It is compiled with `csc` (see `src/build.sh`) against the game's `BepInEx/core` and `BepInEx/interop` assemblies, the `dotnet/` runtime that ships with the BepInEx pack, and a publicized copy of `BigWalkVR.dll` (the `IgnoresAccessChecksTo("BigWalkVR")` attribute lets the runtime allow that). `thunderstore/` holds the Thunderstore package metadata.
