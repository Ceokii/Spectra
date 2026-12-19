using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>Small procedural meshes for holograms and effects (built once, shared).</summary>
    public static class MeshFactory
    {
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        /// <summary>Flat annulus sector in the XY plane facing -Z (towards the viewer). Angles in degrees, 0 = bottom.</summary>
        public static Mesh Sector(float r0, float r1, float a0, float a1, int segments = 48)
        {
            string key = $"sec{r0:F3}_{r1:F3}_{a0:F1}_{a1:F1}_{segments}";
            if (Cache.TryGetValue(key, out var m)) return m;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float a = Mathf.Lerp(a0, a1, t) * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Sin(a), -Mathf.Cos(a), 0f);
                verts.Add(dir * r0);
                verts.Add(dir * r1);
                uvs.Add(new Vector2(t, 0f));
                uvs.Add(new Vector2(t, 1f));
                if (i < segments)
                {
                    int b = i * 2;
                    tris.AddRange(new[] { b, b + 1, b + 3, b, b + 3, b + 2 });
                }
            }
            m = Build(key, verts, uvs, tris);
            return m;
        }

        public static Mesh Ring(float r0, float r1, int segments = 64) => Sector(r0, r1, 0f, 360f, segments);

        public static Mesh Disc(float r, int segments = 48) => Sector(0.0001f, r, 0f, 360f, segments);

        /// <summary>Simple arrow / chevron pointing +X.</summary>
        public static Mesh Chevron(float size)
        {
            string key = "chev" + size;
            if (Cache.TryGetValue(key, out var m)) return m;
            float s = size, w = size * 0.32f;
            var verts = new List<Vector3>
            {
                new Vector3(-s * 0.5f, s * 0.5f), new Vector3(-s * 0.5f + w, s * 0.5f), new Vector3(s * 0.5f, 0f),
                new Vector3(s * 0.5f - w, 0f), new Vector3(-s * 0.5f, -s * 0.5f), new Vector3(-s * 0.5f + w, -s * 0.5f),
            };
            var uvs = new List<Vector2>();
            foreach (var v in verts) uvs.Add(new Vector2(v.x / s + 0.5f, v.y / s + 0.5f));
            var tris = new List<int> { 0, 1, 2, 0, 2, 3, 3, 2, 5, 3, 5, 4 };
            return Build(key, verts, uvs, tris);
        }

        static Mesh Build(string key, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            var m = new Mesh { name = key };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            // double sided: add reversed triangles
            int n = tris.Count;
            for (int i = 0; i < n; i += 3) { tris.Add(tris[i]); tris.Add(tris[i + 2]); tris.Add(tris[i + 1]); }
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            Cache[key] = m;
            return m;
        }
    }
}
