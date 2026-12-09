using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BigWalkVR;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("BigWalkVR")]

// Lets this assembly touch the VR mod's private/internal members at runtime
// (we compile against a publicized copy of BigWalkVR.dll).
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public IgnoresAccessChecksToAttribute(string assemblyName) { AssemblyName = assemblyName; }
        public string AssemblyName { get; }
    }
}

namespace BigWalkVRExtras
{
    // Built against Big Walk VR 1.2.7. The 1.2.x line of the VR mod ships its own GRAB MODE
    // (hold/toggle) and right-stick-down crouch, so this plugin only adds what it lacks:
    //   - AUTO SPRINT setting
    //   - STICK CROUCH toggle mode (right stick down once = crouch, again = stand)
    //   - right joystick click = sit / stand
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.circuit.bigwalkvr", BepInDependency.DependencyFlags.HardDependency)]
    public sealed class ExtrasPlugin : BasePlugin
    {
        public const string Guid = "blowntobytes.bigwalkvr.extras";
        public const string Name = "Big Walk VR Extras";
        public const string Version = "1.1.0";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<bool> AutoSprint;
        internal static ConfigEntry<bool> StickClickSit;
        internal static ConfigEntry<bool> HoldToRecalibrate;
        internal static ConfigEntry<float> HoldSeconds;
        internal static ConfigEntry<bool> CrouchToggle;
        internal static ConfigEntry<float> CrouchThreshold;

        private Harmony harmony;

        public override void Load()
        {
            Logger = Log;

            AutoSprint = Config.Bind("BigWalkVRExtras", "AutoSprint", false,
                "Always sprint while the left joystick is pushed (no stick click needed). Toggle in Settings > Big Walk VR > AUTO SPRINT.");
            StickClickSit = Config.Bind("BigWalkVRExtras", "RightStickClickSit", true,
                "Right joystick click toggles the sitting pose instead of recalibrating height.");
            HoldToRecalibrate = Config.Bind("BigWalkVRExtras", "HoldRightStickToRecalibrate", false,
                "When true: short click = sit/stand, holding the right stick click recalibrates height (the original behaviour).");
            HoldSeconds = Config.Bind("BigWalkVRExtras", "HoldSeconds", 0.5f,
                "How long the right stick must be held to recalibrate height (only if HoldRightStickToRecalibrate is true).");
            CrouchToggle = Config.Bind("BigWalkVRExtras", "StickCrouchToggle", false,
                "Right stick down crouch as a toggle: pull once to crouch, pull again (or jump) to stand. Off = the VR mod's own hold behaviour. Set in Settings > Big Walk VR > STICK CROUCH.");
            CrouchThreshold = Config.Bind("BigWalkVRExtras", "StickCrouchThreshold", 0.7f,
                "How far down the right joystick must be pulled (0..1) to count as a crouch pull in toggle mode.");

            // Pause-menu control hints.
            try
            {
                var controls = VrSettingsMenu.PauseControls;
                for (int i = 0; i < controls.Length; i++)
                {
                    if (controls[i].Item1 == "Reset height" && StickClickSit.Value)
                        controls[i] = (HoldToRecalibrate.Value ? "Sit / stand (hold: reset height)" : "Sit / stand", controls[i].Item2);
                }
            }
            catch (Exception e) { Logger.LogWarning("Could not update pause control hints: " + e.Message); }

            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(ExtrasPlugin).Assembly);
            Logger.LogInfo($"{Name} {Version} loaded (AutoSprint={AutoSprint.Value}, StickClickSit={StickClickSit.Value}, CrouchToggle={CrouchToggle.Value}).");
        }

        public override bool Unload()
        {
            harmony?.UnpatchSelf();
            return true;
        }
    }

    // ------------------------------------------------------------------
    //  Locomotion: right-stick-click sit, auto sprint, stick-crouch toggle
    // ------------------------------------------------------------------
    [HarmonyPatch(typeof(VrLocomotion))]
    internal static class LocomotionPatches
    {
        private static bool wasPressed;
        private static bool longFired;
        private static float pressStart;
        private static bool sitToggleRequested;

        // Virtual sit state (sitting while physically standing).
        private static bool virtualSit;
        private static bool virtualSitConfirmed;
        private static float virtualSitTime;

        // Stick-crouch toggle state.
        private static bool lastStickDown;
        private static bool toggleCrouch;
        private static bool lastCrouchPressed;

        private static bool errorLogged;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(VrLocomotion.Update))]
        private static void UpdatePrefix(ref VrControllerState rightController, bool suppressMovement)
        {
            try
            {
                if (!ExtrasPlugin.StickClickSit.Value) return;

                bool pressed = rightController.StateIsValid && rightController.JoystickPressed;
                float now = Time.unscaledTime;

                if (pressed && !wasPressed)
                {
                    pressStart = now;
                    longFired = false;
                }

                bool passThrough = false;
                if (ExtrasPlugin.HoldToRecalibrate.Value)
                {
                    if (pressed && !longFired && now - pressStart >= ExtrasPlugin.HoldSeconds.Value)
                    {
                        longFired = true;
                        passThrough = true; // let the VR mod see one click -> recalibrate height
                    }
                    else if (!pressed && wasPressed && !longFired && !suppressMovement)
                    {
                        sitToggleRequested = true;
                    }
                }
                else if (pressed && !wasPressed && !suppressMovement)
                {
                    sitToggleRequested = true;
                }

                wasPressed = pressed;
                if (!passThrough) rightController.JoystickClickActive = 0; // swallow the click
            }
            catch (Exception e) { LogOnce("UpdatePrefix", e); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(VrLocomotion.Update))]
        private static void UpdatePostfix(VrControllerState rightController, bool suppressMovement)
        {
            try
            {
                var player = WorldManager.localPlayerCharacter;
                if (player == null) { sitToggleRequested = false; return; }

                var sitter = player.sitter;
                bool sittingNow = sitter != null && sitter.isSittingCorrected;

                if (suppressMovement)
                {
                    sitToggleRequested = false;
                    return;
                }

                // --- Sit / stand on right stick click ---
                if (ExtrasPlugin.StickClickSit.Value)
                {
                    if (sitToggleRequested)
                    {
                        sitToggleRequested = false;
                        virtualSit = !sittingNow;
                        virtualSitConfirmed = false;
                        virtualSitTime = Time.unscaledTime;
                        Haptics.PulseRight();
                    }

                    if (virtualSit)
                    {
                        if (sittingNow) virtualSitConfirmed = true;
                        else if (virtualSitConfirmed || Time.unscaledTime - virtualSitTime > 2f)
                            virtualSit = false; // stood up some other way (jump, etc.)
                    }

                    bool wantSit = VrLocomotion.physicalSitActive || virtualSit;
                    VrLocomotion.sitInputPressed = wantSit != sittingNow;
                }

                // --- Stick crouch toggle (the VR mod itself handles hold) ---
                if (ExtrasPlugin.CrouchToggle.Value)
                {
                    bool stickDown = rightController.StateIsValid
                        && rightController.Joystick.y < -Mathf.Clamp(ExtrasPlugin.CrouchThreshold.Value, 0.2f, 0.95f);
                    if (stickDown && !lastStickDown) toggleCrouch = !toggleCrouch; // each pull flips it
                    if (VrLocomotion.jumpPressedThisFrame) toggleCrouch = false;    // jumping stands you up
                    if (sittingNow) toggleCrouch = false;                          // sitting wins over crouching
                    lastStickDown = stickDown;

                    bool crouch = VrLocomotion.physicalCrouchPressed || toggleCrouch;
                    VrLocomotion.crouchPressedThisFrame = crouch && !lastCrouchPressed;
                    VrLocomotion.crouchPressed = crouch;
                    lastCrouchPressed = crouch;
                }
                else
                {
                    toggleCrouch = false;
                    lastStickDown = false;
                    lastCrouchPressed = VrLocomotion.crouchPressed;
                }

                // --- Auto sprint ---
                if (ExtrasPlugin.AutoSprint.Value && !sittingNow && VrLocomotion.joystickMoveInput.sqrMagnitude > 0f)
                {
                    VrLocomotion.sprintEnabled = true;
                }
            }
            catch (Exception e) { LogOnce("UpdatePostfix", e); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(VrLocomotion.Reset))]
        private static void ResetPostfix()
        {
            wasPressed = false;
            longFired = false;
            sitToggleRequested = false;
            virtualSit = false;
            virtualSitConfirmed = false;
            lastStickDown = false;
            toggleCrouch = false;
            lastCrouchPressed = false;
        }

        private static void LogOnce(string where, Exception e)
        {
            if (errorLogged) return;
            errorLogged = true;
            ExtrasPlugin.Logger.LogError($"{where} failed (feature disabled for this session, VR keeps running): {e}");
        }
    }

    /// Haptics through reflection so a renamed field in a future VR mod update can never throw
    /// inside the VR mod's render loop (that is what broke 1.0.0 on Big Walk VR 1.2.7).
    internal static class Haptics
    {
        private static bool resolved;
        private static FieldInfo rendererField;
        private static FieldInfo clientField;
        private static MethodInfo pulseMethod;

        internal static void PulseRight()
        {
            try
            {
                if (!resolved)
                {
                    resolved = true;
                    rendererField = AccessTools.Field(typeof(BigWalkVrRuntime), "renderer");
                    var rendererType = rendererField?.FieldType;
                    if (rendererType != null)
                    {
                        foreach (var f in AccessTools.GetDeclaredFields(rendererType))
                        {
                            var m = AccessTools.Method(f.FieldType, "PulseRightHaptic");
                            if (m != null && m.GetParameters().Length == 0) { clientField = f; pulseMethod = m; break; }
                        }
                    }
                    if (pulseMethod == null)
                        ExtrasPlugin.Logger.LogInfo("Haptic client not found in this Big Walk VR version; sit toggle will be silent.");
                }
                if (pulseMethod == null) return;
                var renderer = rendererField.GetValue(null);
                var client = renderer == null ? null : clientField.GetValue(renderer);
                if (client != null) pulseMethod.Invoke(client, null);
            }
            catch { pulseMethod = null; }
        }
    }

    // ------------------------------------------------------------------
    //  Settings: extra rows in the Big Walk VR category
    // ------------------------------------------------------------------
    internal sealed class ExtraRow
    {
        public int TypeId;            // SettingsType id (VR mod uses 101..109)
        public string Title;
        public string Label0, Label1, Label2;
        public Func<int> Get;         // selected index
        public Action<int> Set;
        public int Count => Label2 == null ? 2 : 3;
        public string RowName => "BigWalkVR " + Title;
    }

    internal static class ExtraRows
    {
        internal static readonly ExtraRow[] All =
        {
            new ExtraRow
            {
                TypeId = 121, Title = "AUTO SPRINT", Label0 = "OFF", Label1 = "ON",
                Get = () => ExtrasPlugin.AutoSprint.Value ? 1 : 0,
                Set = v => ExtrasPlugin.AutoSprint.Value = v != 0,
            },
            new ExtraRow
            {
                TypeId = 123, Title = "STICK CROUCH", Label0 = "HOLD", Label1 = "TOGGLE",
                Get = () => ExtrasPlugin.CrouchToggle.Value ? 1 : 0,
                Set = v => ExtrasPlugin.CrouchToggle.Value = v != 0,
            },
        };

        internal static ExtraRow Def(SettingsRow row)
        {
            if (row == null) return null;
            int id = (int)row.settingsType;
            foreach (var d in All) if (d.TypeId == id) return d;
            return null;
        }

        internal static bool IsOurs(SettingsRow row) => Def(row) != null;

        internal static void Refresh(SettingsRow row)
        {
            var d = Def(row); if (d == null) return;
            int v = d.Get();
            row.SetUnderlineSingle(row.label0, v == 0);
            row.SetUnderlineSingle(row.label1, v == 1);
            if (d.Count == 3 && row.label2 != null) row.SetUnderlineSingle(row.label2, v == 2);
        }

        internal static void Set(SettingsRow row, int value)
        {
            var d = Def(row); if (d == null) return;
            value = Mathf.Clamp(value, 0, d.Count - 1);
            if (d.Get() != value)
            {
                d.Set(value);
                ExtrasPlugin.AutoSprint.ConfigFile.Save();
            }
            Refresh(row);
        }

        internal static void Cycle(SettingsRow row, int delta)
        {
            var d = Def(row); if (d == null) return;
            int n = d.Count;
            Set(row, ((d.Get() + delta) % n + n) % n);
        }

        internal static SettingsRow Find(SettingsCatagory category, ExtraRow def)
        {
            if (category == null) return null;
            foreach (var r in category.GetComponentsInChildren<SettingsRow>(true))
                if (r != null && (int)r.settingsType == def.TypeId) return r;
            return null;
        }

        /// Creates our rows inside the VR category (cloned from the VR mod's own rows).
        internal static int CreateAll(SettingsCatagory category)
        {
            SettingsRow binaryTemplate = null, ternaryTemplate = null;
            foreach (var r in category.GetComponentsInChildren<SettingsRow>(true))
            {
                if ((int)r.settingsType == 101) binaryTemplate = r;   // TURN MODE  (SNAP / SMOOTH)
                if ((int)r.settingsType == 104) ternaryTemplate = r;  // DEV CAMERA (OFF / HANDHELD / FIRST PERSON)
            }
            if (binaryTemplate == null)
            {
                ExtrasPlugin.Logger.LogWarning("TURN MODE row not found; extra rows not added.");
                return 0;
            }

            int created = 0;
            foreach (var def in All)
            {
                if (Find(category, def) != null) { created++; continue; }

                var template = def.Count == 3 && ternaryTemplate != null ? ternaryTemplate : binaryTemplate;
                var go = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent, false);
                go.name = def.RowName;
                go.transform.localPosition = template.transform.localPosition;
                go.transform.localRotation = template.transform.localRotation;
                go.transform.localScale = template.transform.localScale;
                go.transform.SetAsLastSibling();

                var row = go.GetComponent<SettingsRow>();
                row.settingsType = (SettingsType)def.TypeId;
                VrSettingsMenu.SetText(go, "Title", def.Title);
                if (def.Count == 3)
                {
                    if (row.label2 != null) row.label2.gameObject.SetActive(true);
                    VrSettingsMenu.ConfigureTernaryModeRow(row, def.Label0, def.Label1, def.Label2);
                }
                else VrSettingsMenu.ConfigureBinaryModeRow(row, def.Label0, def.Label1);
                go.SetActive(true);
                Refresh(row);
                created++;
            }
            return created;
        }

        /// Appends our rows to the category's row list, fixes navigation and stacks them below the last visible row.
        internal static void Link(SettingsCatagory category)
        {
            var ours = new List<SettingsRow>();
            foreach (var def in All)
            {
                var r = Find(category, def);
                if (r != null) ours.Add(r);
            }
            if (ours.Count == 0) return;

            var current = category.rows;
            var list = new List<SettingsRow>();
            if (current != null)
                foreach (var r in current) if (r != null && !IsOurs(r)) list.Add(r);

            if (list.Count >= 2)
            {
                var last = list[list.Count - 1].transform;
                var prev = list[list.Count - 2].transform;
                var step = last.localPosition - prev.localPosition;
                for (int i = 0; i < ours.Count; i++)
                    ours[i].transform.localPosition = last.localPosition + step * (i + 1);
            }

            list.AddRange(ours);
            category.rows = new Il2CppReferenceArray<SettingsRow>(list.ToArray());
            for (int i = 0; i < list.Count; i++)
                list[i].SetNavigation(i > 0 ? list[i - 1] : null, i < list.Count - 1 ? list[i + 1] : null);
        }
    }

    [HarmonyPatch(typeof(VrSettingsMenu))]
    internal static class SettingsMenuPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch("AddVrCategory")]
        private static void AddVrCategoryPostfix(SettingsMenu menu)
        {
            try
            {
                var parent = menu.catagoryGraphics.transform.parent;
                SettingsCatagory category = null;
                for (int i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (child.name == "BigWalkVR Settings")
                    {
                        var c = child.GetComponent<SettingsCatagory>();
                        if (c != null) category = c; // last one wins (freshly created)
                    }
                }
                if (category == null)
                {
                    ExtrasPlugin.Logger.LogWarning("BigWalkVR Settings category not found.");
                    return;
                }
                int n = ExtraRows.CreateAll(category);
                if (n > 0)
                {
                    ExtraRows.Link(category);
                    ExtrasPlugin.Logger.LogInfo($"Added {n} extra row(s) (AUTO SPRINT, STICK CROUCH) to the Big Walk VR settings.");
                }
            }
            catch (Exception e)
            {
                ExtrasPlugin.Logger.LogError("Failed to add extra settings rows: " + e);
            }
        }

        // The VR mod rebuilds the row list / navigation whenever the dev-camera mode changes.
        [HarmonyPostfix]
        [HarmonyPatch("RefreshCameraRows")]
        private static void RefreshCameraRowsPostfix(VrSettingsMenu.CameraRowSet rows)
        {
            try
            {
                if (rows?.Category != null) ExtraRows.Link(rows.Category);
            }
            catch (Exception e)
            {
                ExtrasPlugin.Logger.LogError("Failed to relink extra settings rows: " + e);
            }
        }
    }

    // Handle our rows in the game's SettingsRow callbacks (run before the VR mod's own prefixes).
    [HarmonyPatch(typeof(SettingsRow))]
    [HarmonyPriority(Priority.High)]
    internal static class SettingsRowPatches
    {
        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.Start))]
        private static bool Start(SettingsRow __instance)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            __instance.settingsMenu = __instance.GetComponentInParent<SettingsMenu>(true);
            ExtraRows.Refresh(__instance);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.OnEnable))]
        private static bool OnEnable(SettingsRow __instance)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            ExtraRows.Refresh(__instance);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.Refresh))]
        private static bool Refresh(SettingsRow __instance)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            ExtraRows.Refresh(__instance);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.ActionCycle))]
        private static bool ActionCycle(SettingsRow __instance, int delta)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            ExtraRows.Cycle(__instance, delta == 0 ? 1 : delta);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.ActionSelect))]
        private static bool ActionSelect(SettingsRow __instance, int valueIndex)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            ExtraRows.Set(__instance, valueIndex);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.ActionNavigate))]
        private static bool ActionNavigate(SettingsRow __instance) => !ExtraRows.IsOurs(__instance);

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.ActionSetFromSlider))]
        private static bool ActionSetFromSlider(SettingsRow __instance) => !ExtraRows.IsOurs(__instance);

        [HarmonyPrefix, HarmonyPatch(nameof(SettingsRow.ActionBack))]
        private static bool ActionBack(SettingsRow __instance)
        {
            if (!ExtraRows.IsOurs(__instance)) return true;
            __instance.settingsMenu?.GoBackFromCatagory();
            return false;
        }
    }
}
