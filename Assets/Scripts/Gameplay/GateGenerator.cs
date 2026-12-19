using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    public class GateSpec
    {
        public float s;                      // distance along the path
        public GateProtocol protocol;
        public int target;                   // required colour 1..7
        public int targetSlot;               // slot index 0..11 of the correct aperture
        public readonly int[] slots = new int[GateGenerator.Slots]; // 0 = solid wall, 1..7 aperture colour
        public int[] hint = new int[0];      // colours shown in the hint
        public float rotationSpeed;          // deg/s, 0 = static
        public float rotation0;              // deg
        public bool forgiving;               // tutorial gates do not cost integrity
        public string tutorial;              // optional prompt shown while approaching
        public bool turbulenceBefore;        // turbulence field right before this gate
        public int index;                    // index within the sector
    }

    /// <summary>Builds the random sequence of gates for one sector.</summary>
    public class GateGenerator
    {
        public const int Slots = 12;
        public const float SlotAngle = 360f / Slots;
        public const float OrbitRadius = 3.4f;
        /// <summary>Max angular error that still counts as "inside the aperture" (hole r=0.78 m, core r~0.3 m).</summary>
        public const float AngleTolerance = 13.5f;   // v2: generous (the core may graze the rim of the hole)

        readonly System.Random _rng;

        public GateGenerator(int seed) { _rng = new System.Random(seed); }

        int R(int min, int maxExclusive) => _rng.Next(min, maxExclusive);
        float RF(float min, float max) => (float)(min + _rng.NextDouble() * (max - min));
        bool Chance(float p) => _rng.NextDouble() < p;

        public static float SlotCenter(int slot) => Mathf.DeltaAngle(0f, slot * SlotAngle);

        public List<GateSpec> Generate(SectorDefinition def, int sectorIndex, float startS, float spacing, int previousTarget, bool tutorial)
        {
            var list = new List<GateSpec>();
            int prevTarget = previousTarget;
            int prevSlot = 0;
            var protocols = Enabled(def.protocols);
            for (int i = 0; i < def.gateCount; i++)
            {
                var g = new GateSpec { s = startS + i * spacing, index = i };
                // ---- protocol: the newly introduced protocol appears more often in the first half
                GateProtocol p;
                if (tutorial && i < 3) p = GateProtocol.Direct;
                else if (def.introduced != GateProtocol.None && (i < 3 || Chance(0.45f)) && (def.protocols & def.introduced) != 0)
                    p = PickFrom(Enabled(def.introduced));
                else p = protocols[R(0, protocols.Count)];
                if (p == GateProtocol.Echo && (i == 0 || prevTarget == 0)) p = GateProtocol.Direct;
                g.protocol = p;

                // ---- target colour + hint
                int target;
                List<int> tempting = new List<int>();
                switch (p)
                {
                    case GateProtocol.Blend:
                    {
                        int a, b;
                        // v2: mostly neighbours-but-one (1+3 -> 2), the middle is easy to see
                        int gap = Chance(0.75f) ? 2 : 4;
                        do { a = R(1, 8); b = R(1, 8); } while (Mathf.Abs(a - b) != gap);
                        target = (a + b) / 2;
                        g.hint = new[] { Mathf.Min(a, b), Mathf.Max(a, b) };
                        tempting.Add(a); tempting.Add(b);
                        break;
                    }
                    case GateProtocol.Sequence:
                    {
                        int step, start;
                        do
                        {
                            // v2: always single steps, mostly upwards (1,2,3 -> 4)
                            step = Chance(0.75f) ? 1 : -1;
                            start = R(1, 8);
                        } while (start + step * 3 < 1 || start + step * 3 > 7);
                        target = start + step * 3;
                        g.hint = new[] { start, start + step, start + step * 2 };
                        tempting.Add(start + step * 2);
                        break;
                    }
                    case GateProtocol.Inversion:
                    {
                        int c;
                        do { c = R(1, 8); } while (c == 4 && Chance(0.8f));
                        target = Spectrum.Complement(c);
                        g.hint = new[] { c };
                        if (c != target) tempting.Add(c);
                        break;
                    }
                    case GateProtocol.Echo:
                        target = prevTarget;
                        g.hint = new int[0];
                        break;
                    default:
                        do { target = R(1, 8); } while (target == prevTarget && Chance(0.6f));
                        g.hint = new[] { target };
                        break;
                }
                g.target = target;

                // ---- apertures
                int count = tutorial && i == 0 ? 1 : tutorial && i == 1 ? 1 : R(def.apertures.x, def.apertures.y + 1);
                count = Mathf.Clamp(count, 1, 5);
                var colours = new List<int> { target };
                foreach (var t in tempting)
                    if (colours.Count < count && !colours.Contains(t) && Spectrum.IsValid(t)) colours.Add(t);
                int guard = 0;
                while (colours.Count < count && guard++ < 50)
                {
                    int c = R(1, 8);
                    if (!colours.Contains(c)) colours.Add(c);
                }

                // slot for the target: limit how far it jumps from the previous one in early sectors
                int maxJump = sectorIndex <= 1 ? 3 : 4;   // v2: smaller wheel swings between gates
                int tSlot;
                if (tutorial && i == 0) tSlot = 1;   // very first gate: just right of the bottom
                else if (tutorial && i == 1) tSlot = Slots - 2;
                else
                {
                    guard = 0;
                    do { tSlot = (prevSlot + R(-maxJump, maxJump + 1) + Slots) % Slots; }
                    while (i == 0 && Mathf.Abs(SlotCenter(tSlot)) > 100f && guard++ < 30);
                }
                g.targetSlot = tSlot;
                g.slots[tSlot] = target;

                var free = new List<int>();
                for (int k = 0; k < Slots; k++)
                {
                    int d = Mathf.Min((k - tSlot + Slots) % Slots, (tSlot - k + Slots) % Slots);
                    if (d >= 2) free.Add(k);
                }
                for (int c = 1; c < colours.Count && free.Count > 0; c++)
                {
                    int pick = free[R(0, free.Count)];
                    g.slots[pick] = colours[c];
                    free.RemoveAll(k => Mathf.Min((k - pick + Slots) % Slots, (pick - k + Slots) % Slots) < 2);
                }

                // ---- motion & hazards
                if (!tutorial && i > 1 && Chance(def.rotatingChance))
                {
                    g.rotationSpeed = def.rotationSpeed * (Chance(0.5f) ? 1 : -1) * RF(0.7f, 1.2f);
                }
                g.turbulenceBefore = i == 5;
                // v2: the first two gates of every sector are a free warm-up, the tutorial has three
                g.forgiving = tutorial ? i < 3 : i < 2;
                string Ans() => $"<color=#{Spectrum.Hex(target)}>{target} · {Spectrum.Name(target)}</color>";
                if (tutorial)
                {
                    if (i == 0) g.tutorial = "Поверните РУЛЬ, чтобы провести Ядро в проём";
                    else if (i == 1) g.tutorial = $"Цвет Ядра = передача КПП. Включите {Ans()}";
                    else if (i == 2) g.tutorial = "Цвет в центре Врат подсказывает, какой проём открыт";
                }
                else if (i < 2 && (p & def.introduced) != 0)
                {
                    // a new rule is always explained on its first gates, together with the answer
                    switch (p)
                    {
                        case GateProtocol.Blend: g.tutorial = $"Смешение: цвет между {g.hint[0]} и {g.hint[1]} — это {Ans()}"; break;
                        case GateProtocol.Sequence: g.tutorial = $"Ритм: {g.hint[0]} → {g.hint[1]} → {g.hint[2]} → дальше {Ans()}"; break;
                        case GateProtocol.Inversion: g.tutorial = $"Инверсия: напротив {g.hint[0]} стоит {Ans()}"; break;
                        case GateProtocol.Echo: g.tutorial = $"Эхо «?»: оставьте прошлый цвет — {Ans()}"; break;
                    }
                }
                prevTarget = target;
                prevSlot = tSlot;
                list.Add(g);
            }
            return list;
        }

        static List<GateProtocol> Enabled(GateProtocol mask)
        {
            var l = new List<GateProtocol>();
            foreach (GateProtocol p in new[] { GateProtocol.Direct, GateProtocol.Blend, GateProtocol.Sequence, GateProtocol.Inversion, GateProtocol.Echo })
                if ((mask & p) != 0) l.Add(p);
            if (l.Count == 0) l.Add(GateProtocol.Direct);
            return l;
        }

        GateProtocol PickFrom(List<GateProtocol> l) => l[R(0, l.Count)];
    }
}
