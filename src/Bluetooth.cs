using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// Match a paired device to profile nodes in the same Windows device container.
internal static class Bluetooth {
    [StructLayout(LayoutKind.Sequential)]
    struct Key {public Guid guid; public uint id; public Key(string g,uint n){guid=new Guid(g);id=n;}}
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out uint size,string filter,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter,[Out]char[] ids,uint length,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint node,ref Key key,out uint type,[Out]byte[] data,ref uint length,uint flags);
    static byte[] Prop(uint node,string guid,uint pid,uint expected) {
        Key k=new Key(guid,pid); byte[] b=new byte[1024]; uint len=(uint)b.Length,type;
        if(CM_Get_DevNode_PropertyW(node,ref k,out type,b,ref len,0)!=0 || type!=expected) return new byte[0];
        Array.Resize(ref b,(int)len);return b;
    }
    internal static string Scan() {
        var levels=new Dictionary<Guid,int>();
        var rows=new List<Tuple<Guid,string,string,bool?>>();
        foreach(string bus in new[]{"BTHENUM","BTHLE","BTHLEDEVICE"}) {
            const uint flags=0x101; // enumerator filter + currently present
            uint size;
            if(CM_Get_Device_ID_List_SizeW(out size,bus,flags)!=0 || size<2) continue;
            var ids=new char[size];
            if(CM_Get_Device_ID_ListW(bus,ids,size,flags)!=0) continue;
            foreach(string id in new string(ids).Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries)) {
                uint node;
                if(CM_Locate_DevNodeW(out node,id,0)!=0) continue;
                var group=Prop(node,"8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c",2,13);
                if(group.Length!=16)continue;
                Guid container=new Guid(group);
                var level=Prop(node,"104ea319-6ee2-4701-bd47-8ddbf425bbe5",2,3);
                if(level.Length==1 && level[0]<=100) levels[container]=level[0];
                if(!id.StartsWith(bus+@"\DEV_",StringComparison.OrdinalIgnoreCase))continue;
                var cls=Prop(node,"2bd67d8b-8beb-48d5-87e0-6cda3428040a",4,7);
                if(cls.Length!=4)continue;
                uint cod=BitConverter.ToUInt32(cls,0),major=(cod>>8)&31;
                string kind=major==4?"H":major==5 && (cod&128)!=0?"M":null;
                if(kind==null)continue;
                string name=Encoding.Unicode.GetString(Prop(node,"a45c254e-df1c-4efd-8020-67d146a850e0",14,18)).TrimEnd('\0').Replace("|"," ").Replace("\n"," ").Replace("\r"," ");
                if(name.Length==0)continue;
                var con=Prop(node,"83da6326-97a6-4088-9453-a1923f573b29",15,17);
                bool? connected=con.Length==1?(bool?)(con[0]!=0):null;
                rows.Add(Tuple.Create(container,kind,name,connected));
            }
        }
        var lines=new List<string>();
        foreach(var row in rows) {
            int pct;
            string value=row.Item4==false?"Отключено":row.Item4==true && levels.TryGetValue(row.Item1,out pct)?pct+"%":row.Item4==true?"Заряд недоступен":"Нет данных";
            lines.Add(row.Item2+"|"+row.Item3+"|"+value);
        }
        return string.Join("\n",lines.ToArray());
    }
}
