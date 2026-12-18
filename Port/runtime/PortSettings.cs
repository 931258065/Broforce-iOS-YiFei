using System;
using System.IO;
using System.Globalization;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// User settings for the port's on-screen controls and mod panel, persisted as JSON in
    /// the app's Documents folder (Application.persistentDataPath).
    /// </summary>
    [Serializable]
    public sealed class PortSettings
    {
        public float stickScale = 1f;
        public float stickOpacity = 1f;
        public float buttonScale = 1f;
        public float buttonOpacity = 1f;
        public bool stickOnRight;
        public bool hideStick;
        public string selectedBro = "";
        // Edit-mode overrides. Negative = use the built-in position.
        public float stickPosX = -1f;
        public float stickPosY = -1f;
        // "index=dx,dy;index=dx,dy" normalised offsets for the on-screen buttons.
        public string buttonOffsets = "";
        // Per-button size/opacity overrides, same "index=value" encoding.
        public string buttonSizes = "";
        public string buttonAlphas = "";
        // Cheat / overlay preferences (persisted so auto-save can restore them on launch).
        public bool showFps = true;
        public bool showDebug = true;
        public bool autoSaveCheats = true;
        public bool cheatLives;
        public bool cheatAmmo;
        public bool cheatHealth;
        public bool cheatFuel;
        public float timeScale = 1f;
        public bool flexKeep;
        public bool flexAll;
        public int flexPower;

        [NonSerialized] static PortSettings instance;

        public static PortSettings Instance
        {
            get
            {
                if (instance == null) Load();
                return instance;
            }
        }

        static string Path_
        {
            get { return Path.Combine(Application.persistentDataPath, "port-settings.json"); }
        }

        // Simple key=value file: the net35 Unity profile this runtime compiles against does
        // not expose JsonUtility, and the settings are small.
        public static void Load()
        {
            instance = new PortSettings();
            try
            {
                if (!File.Exists(Path_)) return;
                string[] lines = File.ReadAllLines(Path_);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    float f;
                    bool b;
                    switch (k)
                    {
                        case "stickScale": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.stickScale = f; break;
                        case "stickOpacity": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.stickOpacity = f; break;
                        case "buttonScale": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.buttonScale = f; break;
                        case "buttonOpacity": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.buttonOpacity = f; break;
                        case "stickOnRight": if (bool.TryParse(v, out b)) instance.stickOnRight = b; break;
                        case "hideStick": if (bool.TryParse(v, out b)) instance.hideStick = b; break;
                        case "selectedBro": instance.selectedBro = v; break;
                        case "stickPosX": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.stickPosX = f; break;
                        case "stickPosY": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.stickPosY = f; break;
                        case "buttonOffsets": instance.buttonOffsets = v; break;
                        case "buttonSizes": instance.buttonSizes = v; break;
                        case "buttonAlphas": instance.buttonAlphas = v; break;
                        case "showFps": if (bool.TryParse(v, out b)) instance.showFps = b; break;
                        case "showDebug": if (bool.TryParse(v, out b)) instance.showDebug = b; break;
                        case "autoSaveCheats": if (bool.TryParse(v, out b)) instance.autoSaveCheats = b; break;
                        case "cheatLives": if (bool.TryParse(v, out b)) instance.cheatLives = b; break;
                        case "cheatAmmo": if (bool.TryParse(v, out b)) instance.cheatAmmo = b; break;
                        case "cheatHealth": if (bool.TryParse(v, out b)) instance.cheatHealth = b; break;
                        case "cheatFuel": if (bool.TryParse(v, out b)) instance.cheatFuel = b; break;
                        case "timeScale": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) instance.timeScale = f; break;
                        case "flexKeep": if (bool.TryParse(v, out b)) instance.flexKeep = b; break;
                        case "flexAll": if (bool.TryParse(v, out b)) instance.flexAll = b; break;
                        case "flexPower": { int pi; if (int.TryParse(v, out pi)) instance.flexPower = pi; break; }
                    }
                }
            }
            catch (Exception) { instance = new PortSettings(); }
        }

        public void Save()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("stickScale=" + stickScale.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("stickOpacity=" + stickOpacity.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("buttonScale=" + buttonScale.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("buttonOpacity=" + buttonOpacity.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("stickOnRight=" + stickOnRight);
                sb.AppendLine("hideStick=" + hideStick);
                sb.AppendLine("selectedBro=" + (selectedBro ?? ""));
                sb.AppendLine("stickPosX=" + stickPosX.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("stickPosY=" + stickPosY.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("buttonOffsets=" + (buttonOffsets ?? ""));
                sb.AppendLine("buttonSizes=" + (buttonSizes ?? ""));
                sb.AppendLine("buttonAlphas=" + (buttonAlphas ?? ""));
                sb.AppendLine("showFps=" + showFps);
                sb.AppendLine("showDebug=" + showDebug);
                sb.AppendLine("autoSaveCheats=" + autoSaveCheats);
                sb.AppendLine("cheatLives=" + cheatLives);
                sb.AppendLine("cheatAmmo=" + cheatAmmo);
                sb.AppendLine("cheatHealth=" + cheatHealth);
                sb.AppendLine("cheatFuel=" + cheatFuel);
                sb.AppendLine("timeScale=" + timeScale.ToString("R", CultureInfo.InvariantCulture));
                sb.AppendLine("flexKeep=" + flexKeep);
                sb.AppendLine("flexAll=" + flexAll);
                sb.AppendLine("flexPower=" + flexPower);
                File.WriteAllText(Path_, sb.ToString());
            }
            catch (Exception) { }
        }

        public void ResetControls()
        {
            stickScale = 1f;
            stickOpacity = 1f;
            buttonScale = 1f;
            buttonOpacity = 1f;
            stickOnRight = false;
            hideStick = false;
            stickPosX = -1f;
            stickPosY = -1f;
            buttonOffsets = "";
            buttonSizes = "";
            buttonAlphas = "";
            // Layout only: keep FPS/debug/cheat/time-scale/Flex preferences intact.
            Save();
        }
    }
}
