using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static partial class Desk {
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct FileIdentity {
        public uint Attr,CreatedLo,CreatedHi,AccessLo,AccessHi,WriteLo,WriteHi;
        public uint Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo;
        internal bool Same(FileIdentity other){
            return Volume==other.Volume&&IndexHi==other.IndexHi&&IndexLo==other.IndexLo&&
                   CreatedLo==other.CreatedLo&&CreatedHi==other.CreatedHi;
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,
        uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileIdentity info);
    internal static bool IdentityOf(string path,out FileIdentity id){
        id=new FileIdentity();
        if(!Local(path))return false;
        // Metadata only. Open an existing folder or file, never follow a link.
        using(var h=CreateFileW(path,0,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
            return !h.IsInvalid&&GetFileInformationByHandle(h,out id)&&
                (id.Attr&(uint)FileAttributes.ReparsePoint)==0&&(id.IndexHi|id.IndexLo)!=0;
        }
    }
}
