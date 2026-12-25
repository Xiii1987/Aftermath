using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Local +Y maps to world +Z. Cell indices run west to east, then south to north.
    public sealed class TownshipPlan : ScriptableObject
    {
        public const int DefaultAcross=16, Cells=25, Metres=5;
        public const int ChunkSize=Cells*Metres;
        public static RectInt Window(int centre,int radius,int Across)
        {
            int x=centre%Across,y=centre/Across;
            int left=Mathf.Max(0,x-radius),bottom=Mathf.Max(0,y-radius);
            return new RectInt(left,bottom,Mathf.Min(Across,x+radius+1)-left,Mathf.Min(Across,y+radius+1)-bottom);
        }
        public enum Use : byte { Green, Arterial, Secondary, Local, Housing, Shops, Industry, Link }

        [Serializable]
        public class Rules
        {
            // Zero is the original 2 km layout for assets saved before size selection.
            public int chunksAcross;
            public int Across=>chunksAcross==4 || chunksAcross==8 ? chunksAcross : DefaultAcross;
            public int Total=>Across*Across;
            public int Size=>Across*ChunkSize;
            public float plotBuffer=5;
            public int seed = 11388;
            public float density = .85f, falloff = .96f;
            public int housing = 70, shops = 20, industry = 10;
            public int links = 4;
            public float arterialWidth=7.5f, secondaryWidth=6.5f, linkWidth=5.5f, localWidth=4.5f;
            public float pavement=1.5f, rounding=1;
            public int mains = 2, feeders = 10, streets = 180;
            public float bend = .68f, spacing = 60, length = 220, closes = .32f;
            public int centres = 3, estates = 2;
            public float retailRadius = 135, industrialRadius = 185, mixed = .04f;
            public Layout layout;
            public float frontage = 9, gardenDepth = 19;
        }

        public static int Priority(Use use) => use==Use.Arterial ? 4 : use==Use.Secondary ? 3 : use==Use.Link ? 2 : 1;
        public static float Asphalt(Rules rules,Use use) => use==Use.Arterial ? rules.arterialWidth :
            use==Use.Secondary ? rules.secondaryWidth : use==Use.Link ? rules.linkWidth : rules.localWidth;

        public enum Layout { Mixed, Crescents, ShortCloses }

        // Continuous geometry in metres. Keep the original cell format for V1 assets.
        [Serializable]
        public class Route
        {
            public Use use;
            public Vector2[] points;
        }

        [Serializable]
        public struct Plot
        {
            public Use use;
            public Vector2 centre, along;
            public float frontage, depth;
            public int route;
        }

        [Serializable]
        public struct District
        {
            public Use use;
            public Vector2 centre;
            public float radius;
        }

        [Serializable]
        public class Chunk
        {
            public byte[] cells = new byte[Cells * Cells];
            public Use At(int x, int y) => (Use)cells[y * Cells + x];
        }

        public Route[] routes;
        public Plot[] plots;
        public District[] districts;
        public Rules rules;
        public Chunk[] chunks;
        public Chunk GetChunk(int x, int y)
        {
            int Across=rules.Across;
            if ((uint)x >= Across || (uint)y >= Across) throw new ArgumentOutOfRangeException();
            return chunks[y * Across + x];
        }

        public Use At(int x, int y) => GetChunk(x / Cells, y / Cells).At(x % Cells, y % Cells);
    }
}
