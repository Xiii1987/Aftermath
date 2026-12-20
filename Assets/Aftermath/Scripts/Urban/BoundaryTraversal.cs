using UnityEngine;

namespace Aftermath.Prototype
{
    // Mirrored four-bit masks. A fence divides cells without consuming a garden tile.
    public static class BoundaryTraversal
    {
        public static byte Bit(Vector2Int d)=>d==Vector2Int.right?(byte)1:d==Vector2Int.left?(byte)2:
            d==Vector2Int.up?(byte)4:d==Vector2Int.down?(byte)8:(byte)0;
        static bool In(Vector2Int p,int w,int h)=>p.x>=0&&p.y>=0&&p.x<w&&p.y<h;
        public static void Block(byte[] masks,int w,int h,Vector2Int a,Vector2Int b){
            byte bit=Bit(b-a);if(bit==0)return;
            if(In(a,w,h))masks[a.y*w+a.x]|=bit;
            if(In(b,w,h))masks[b.y*w+b.x]|=Bit(a-b);
        }
        public static void Clear(byte[] masks,int w,int h,Vector2Int a,Vector2Int b){
            byte bit=Bit(b-a);if(bit==0)return;
            if(In(a,w,h))masks[a.y*w+a.x]&=(byte)~bit;
            if(In(b,w,h))masks[b.y*w+b.x]&=(byte)~Bit(a-b);
        }
        // Permits checking an edge with one endpoint outside an authored plot, for frontage validation.
        public static bool Blocked(byte[] masks,int w,int h,Vector2Int a,Vector2Int b){
            byte bit=Bit(b-a);if(bit==0)return false;
            return (In(a,w,h)&&(masks[a.y*w+a.x]&bit)!=0)||
                (In(b,w,h)&&(masks[b.y*w+b.x]&Bit(a-b))!=0);
        }
    }
}
