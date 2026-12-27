using UnityEngine;

namespace Aftermath.Prototype
{
    // Temporary construction buffers. Keep the fallback generator's dimensions independent.
    public sealed class TownshipChunk
    {
        public const int Size=TownshipPlan.ChunkSize, Count=Size*Size;
        public readonly Tile[] navigation=new Tile[Count];
        public readonly UrbanSurface[] surface=new UrbanSurface[Count];
        public readonly bool[] reserved=new bool[Count];
        public readonly bool[] hard=new bool[Count];
        public bool[] riverMargin;
        public readonly int seed;
        public readonly Vector2Int coordinate;
        public TownshipChunk(int worldSeed,int index,int across)
        {
            seed=worldSeed;
            coordinate=new Vector2Int(index%across,index/across);
        }
    }
}
