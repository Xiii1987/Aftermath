using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Capture the visible editor client area as a Windows clipboard DIB.
    internal static class SuiteClipboardCapture
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfoHeader
        {
            public uint size;
            public int width,height;
            public ushort planes,bitCount;
            public uint compression,imageSize;
            public int xPelsPerMeter,yPelsPerMeter;
            public uint coloursUsed,coloursImportant;
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr memory);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfoHeader info,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest,int x,int y,int width,int height,IntPtr source,int sx,int sy,uint operation);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);

        internal static void Copy(Rect window,float pixelsPerPoint)
        {
            if(Application.platform!=RuntimePlatform.WindowsEditor)
                throw new PlatformNotSupportedException("Windows Editor required");
            int x=Mathf.RoundToInt(window.x*pixelsPerPoint),y=Mathf.RoundToInt(window.y*pixelsPerPoint);
            int width=Mathf.RoundToInt(window.width*pixelsPerPoint),height=Mathf.RoundToInt(window.height*pixelsPerPoint);
            if(width<=0||height<=0)throw new InvalidOperationException("Empty window");
            int bytes=checked(width*height*4);
            var header=new BitmapInfoHeader{
                size=(uint)Marshal.SizeOf(typeof(BitmapInfoHeader)),width=width,height=-height,
                planes=1,bitCount=32,imageSize=(uint)bytes
            };
            IntPtr screen=IntPtr.Zero,dc=IntPtr.Zero,bitmap=IntPtr.Zero,previous=IntPtr.Zero,memory=IntPtr.Zero;
            bool opened=false;
            try{
                screen=GetDC(IntPtr.Zero);
                if(screen==IntPtr.Zero)throw new InvalidOperationException("Screen unavailable");
                dc=CreateCompatibleDC(screen);
                bitmap=CreateDIBSection(screen,ref header,0,out var bits,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||bitmap==IntPtr.Zero||bits==IntPtr.Zero)throw new InvalidOperationException("Capture allocation failed");
                previous=SelectObject(dc,bitmap);
                if(!BitBlt(dc,0,0,width,height,screen,x,y,0x00CC0020|0x40000000))
                    throw new InvalidOperationException("Screen capture failed");
                int headerSize=(int)header.size;
                memory=GlobalAlloc(0x0042,(UIntPtr)(uint)checked(headerSize+bytes));
                if(memory==IntPtr.Zero)throw new InvalidOperationException("Clipboard allocation failed");
                IntPtr dest=GlobalLock(memory);
                if(dest==IntPtr.Zero)throw new InvalidOperationException("Clipboard lock failed");
                try{
                    Marshal.StructureToPtr(header,dest,false);
                    var data=new byte[bytes];
                    Marshal.Copy(bits,data,0,bytes);
                    Marshal.Copy(data,0,IntPtr.Add(dest,headerSize),bytes);
                }finally{GlobalUnlock(memory);}
                opened=OpenClipboard(GetActiveWindow());
                if(!opened||!EmptyClipboard()||SetClipboardData(8,memory)==IntPtr.Zero)
                    throw new InvalidOperationException("Clipboard unavailable");
                memory=IntPtr.Zero; // Windows owns the allocation.
            }finally{
                if(opened)CloseClipboard();
                if(memory!=IntPtr.Zero)GlobalFree(memory);
                if(previous!=IntPtr.Zero&&dc!=IntPtr.Zero)SelectObject(dc,previous);
                if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
                if(dc!=IntPtr.Zero)DeleteDC(dc);
                if(screen!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,screen);
            }
        }
    }
}
