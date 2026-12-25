using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Local +Y maps to world +Z. Cell indices run west to east, then south to north.
    public sealed class TownshipPlan : ScriptableObject
    {
        public const int Across = 8, Cells = 50, Metres = 5, Width = Across * Cells;
        public enum Use : byte { Green, Arterial, Secondary, Local, Housing, Shops, Industry }

        [Serializable]
        public class Rules
        {
            public int seed = 11388;
            public float density = .85f, falloff = .96f;
            public int housing = 75, shops = 15, industry = 10;
        }

        [Serializable]
        public class Chunk
        {
            public byte[] cells = new byte[Cells * Cells];
            public Use At(int x, int y) => (Use)cells[y * Cells + x];
        }

        public Rules rules;
        public Chunk[] chunks;
        public Chunk GetChunk(int x, int y)
        {
            if ((uint)x >= Across || (uint)y >= Across) throw new ArgumentOutOfRangeException();
            return chunks[y * Across + x];
        }

        public Use At(int x, int y) => GetChunk(x / Cells, y / Cells).At(x % Cells, y % Cells);
    }
}
