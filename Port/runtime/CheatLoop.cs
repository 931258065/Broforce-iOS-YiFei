using System;
using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>Periodic cheat upkeep that cannot be expressed as a single patch:
    /// mech fuel top-up, flex powers, time scale, and restoring saved cheat flags.</summary>
    public sealed class CheatLoop : MonoBehaviour
    {
        static Type heroType;
        static FieldInfo playersField;
        static Type mechType;
        static FieldInfo mechFuelField;
        static bool resolved;
        float next;
        float nextFlex;
        bool customTimeApplied;

        void Start()
        {
            Hooks.LoadCheats();
        }

        void Update()
        {
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.4f;
            try { NetDirect.Tick(); } catch (Exception) { }
            try { if (Hooks.infiniteFuel) TopUpMechFuel(); } catch (Exception) { }
            try { ApplyTimeScale(); } catch (Exception) { }
            try { ApplyFlex(); } catch (Exception) { }
        }

        void ApplyTimeScale()
        {
            float scale = PortSettings.Instance.timeScale;
            if (scale < 0.2f) scale = 0.2f;
            if (scale > 3f) scale = 3f;
            string scene = Application.loadedLevelName;
            if (scene != "Test Evan2")
            {
                if (customTimeApplied)
                {
                    if (Time.timeScale > 0.02f && Time.timeScale < 3f) Time.timeScale = 1f;
                    customTimeApplied = false;
                }
                return;                                        // only in gameplay levels
            }
            if (Time.timeScale <= 0.01f) return;               // game paused: leave 0 alone
            if (Mathf.Abs(scale - 1f) < 0.01f)
            {
                // Back to 1x: undo our custom scale once, then stop touching Time.timeScale
                // so the game's own slow-motion effects (airstrike, time-slow) keep working.
                if (customTimeApplied)
                {
                    if (Time.timeScale > 0.02f && Time.timeScale < 3f) Time.timeScale = 1f;
                    customTimeApplied = false;
                }
                return;
            }
            customTimeApplied = true;
            if (Mathf.Abs(Time.timeScale - scale) > 0.02f) Time.timeScale = scale;
        }

        void ApplyFlex()
        {
            if (Time.realtimeSinceStartup < nextFlex) return;
            nextFlex = Time.realtimeSinceStartup + 1.2f;
            // flexAll is handled by the HasFlexPower patches; giving FlexInvulnerability would
            // leave the player permanently invulnerable after flex-all is switched off.
            if (!Hooks.flexAll && Hooks.flexKeep) Hooks.GiveFlex(Hooks.flexPower);
        }

        void Resolve()
        {
            if (resolved) return;
            resolved = true;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = asm.GetType("HeroController", false); } catch (Exception) { t = null; }
                if (t == null) continue;
                heroType = t;
                playersField = t.GetField("players", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Type mech = null;
                try { mech = t.Assembly.GetType("MookArmouredGuy", false); } catch (Exception) { mech = null; }
                if (mech != null)
                {
                    mechType = mech;
                    mechFuelField = mech.GetField("jetPackFuel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                break;
            }
        }

        void TopUpMechFuel()
        {
            Resolve();
            if (mechType == null || mechFuelField == null) return;
            UnityEngine.Object[] mechs = FindObjectsOfType(mechType);
            for (int i = 0; i < mechs.Length; i++)
            {
                try { mechFuelField.SetValue(mechs[i], 1f); } catch (Exception) { }
            }
        }
    }
}
