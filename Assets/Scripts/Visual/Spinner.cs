using System.Globalization;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Constant rotation for machinery in the biome kit. Blender objects named "..__spinY20" / "..__spinZ-9"
    /// get one automatically (axis in Unity local space, degrees per second).
    /// </summary>
    public class Spinner : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        public float speed = 20f;

        void Update() => transform.Rotate(axis, speed * Time.deltaTime, Space.Self);

        public static void AttachByName(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                int i = t.name.IndexOf("__spin", System.StringComparison.Ordinal);
                if (i < 0 || t.name.Length < i + 8) continue;
                char ax = t.name[i + 6];
                var num = t.name.Substring(i + 7);
                int cut = num.IndexOfAny(new[] { '.', ' ' }, 1);   // Blender duplicates add ".001"
                if (cut > 0) num = num.Substring(0, cut);
                if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var sp)) continue;
                var s = t.gameObject.GetComponent<Spinner>();
                if (s == null) s = t.gameObject.AddComponent<Spinner>();
                s.axis = ax == 'Z' ? Vector3.forward : ax == 'X' ? Vector3.right : Vector3.up;
                s.speed = sp;
            }
        }
    }
}
