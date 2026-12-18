using System.Text;
using System.IO;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Writes a small runtime log to Documents so the port can be diagnosed over Wi-Fi
    /// (`pymobiledevice3 apps pull`), without a cable or a Mac-attached device. It records
    /// whether the overlay's Update/OnGUI still run, which is what decides why every control
    /// vanishes on the pause screen.
    /// </summary>
    public sealed class Diagnostics : MonoBehaviour
    {
        public static Diagnostics instance;

        string path;
        float next;
        int updates;
        int guiCalls;
        int repaints;

        void Awake()
        {
            instance = this;
            path = Path.Combine(Application.persistentDataPath, "port-log.txt");
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 400000) File.Delete(path);
                File.AppendAllText(path, "\n=== session " + System.DateTime.Now.ToString("HH:mm:ss") + " ===\n");
            }
            catch { }
        }

        public void Gui(bool repaint)
        {
            guiCalls++;
            if (repaint) repaints++;
        }

        public string Status()
        {
            return "ui=" + guiCalls + " rp=" + repaints + " tf=" + Application.targetFrameRate + " ts=" + Time.timeScale.ToString("F1")
                + " dl=" + DevLink.State + " " + Application.loadedLevelName;
        }

        public static void Write(string line)
        {
            if (instance == null) return;
            instance.Append(line);
        }

        void Append(string line)
        {
            try { File.AppendAllText(path, line + "\n"); } catch { }
            DevLink.Send("DIAG " + line);
        }

        void Update()
        {
            updates++;
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 1f;
            var sb = new StringBuilder();
            sb.Append("t=").Append(Time.realtimeSinceStartup.ToString("F1"))
              .Append(" frames=").Append(Time.frameCount)
              .Append(" updates=").Append(updates)
              .Append(" gui=").Append(guiCalls)
              .Append(" repaint=").Append(repaints)
              .Append(" timeScale=").Append(Time.timeScale)
              .Append(" screen=").Append(Screen.width).Append('x').Append(Screen.height)
              .Append(" scene=").Append(Application.loadedLevelName)
              .Append(" overlay=").Append(FindObjectOfType<TouchControls>() != null ? "yes" : "no")
              .Append(" touches=").Append(Input.touchCount);
            Append(sb.ToString());
            updates = 0;
            guiCalls = 0;
            repaints = 0;
        }
    }
}
