using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Check session states on both G435 endpoints. No samples or application names are requested.
internal static class Audio {
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { void Enum(int flow,int mask,out IntPtr unused); void Default(int flow,int role,out IntPtr unused); void Get([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice d); }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {void Activate(ref Guid id,int context,IntPtr args,[MarshalAs(UnmanagedType.Interface)]out IManager m);}
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager {void Control(); void Volume(); void Sessions(out ISessions sessions);}
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions {void Count(out int count); void Get(int i,out ISession s);}
    [ComImport,Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession {void State(out int state);}
    public static bool Idle() {
        IDevices devices=(IDevices)new Enumerator();
        try {
            foreach(string flow in new[]{"Render","Capture"}) {
                bool found=false;
                using(var root=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\"+flow)) {
                    if(root==null) return false;
                    foreach(string id in root.GetSubKeyNames()) using(var key=root.OpenSubKey(id)) using(var props=key.OpenSubKey("Properties")) {
                        if(Convert.ToInt32(key.GetValue("DeviceState",0))!=1 || props==null) continue;
                        string name=Convert.ToString(props.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6"));
                        if(name.IndexOf("G435",StringComparison.OrdinalIgnoreCase)<0) continue;
                        found=true;
                        IDevice endpoint; devices.Get((flow=="Render"?"{0.0.0.00000000}.":"{0.0.1.00000000}.")+id,out endpoint);
                        IManager manager; Guid iid=typeof(IManager).GUID;
                        try {endpoint.Activate(ref iid,23,IntPtr.Zero,out manager);} finally {Marshal.ReleaseComObject(endpoint);}
                        ISessions sessions;
                        try {manager.Sessions(out sessions);} finally {Marshal.ReleaseComObject(manager);}
                        try {
                            int count; sessions.Count(out count);
                            for(int i=0;i<count;i++) {
                                ISession session; sessions.Get(i,out session);
                                try {int state; session.State(out state); if(state==1) return false;}
                                finally {Marshal.ReleaseComObject(session);}
                            }
                        } finally {Marshal.ReleaseComObject(sessions);}
                    }
                }
                if(!found) return false;
            }
            return true;
        } finally {Marshal.ReleaseComObject(devices);}
    }
}

