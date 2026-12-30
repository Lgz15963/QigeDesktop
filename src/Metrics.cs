using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Qige
{
    public enum Metric { Upload, Download, Memory, Cpu, Empty }
    public enum BarSide { Tray, Apps, Center }

    public sealed class MonitorSettings
    {
        public bool Enabled { get; set; }=true;
        public BarSide Position { get; set; }=BarSide.Tray;
        // Row-major. A swap keeps each sensor visible at most once.
        public Metric[] Cells { get; set; }=new[]{Metric.Upload,Metric.Memory,Metric.Download,Metric.Cpu};
        internal MonitorSettings Copy()=>new MonitorSettings{Enabled=Enabled,Position=Position,Cells=(Metric[])Cells.Clone()};
        internal void Select(int cell,Metric value)
        {
            int old=Array.IndexOf(Cells,value);
            if(value!=Metric.Empty && old>=0)Cells[old]=Cells[cell];
            Cells[cell]=value;
        }
        internal void Validate()
        {
            if(Cells==null || Cells.Length!=4 || !Enum.IsDefined(typeof(BarSide),Position) ||
                Cells.Any(c=>!Enum.IsDefined(typeof(Metric),c)) ||
                Cells.Where(c=>c!=Metric.Empty).GroupBy(c=>c).Any(g=>g.Count()>1) ||
                (Enabled && Cells.All(c=>c==Metric.Empty)))throw new InvalidDataException("任务栏排列无效");
        }
    }

    internal struct MeterReading
    {
        static readonly string[] Units={"KB/s","MB/s","GB/s","TB/s"};
        internal int Cpu,Memory;
        internal double Upload,Download;
        internal static string Rate(double bytes)
        {
            if(bytes<0 || double.IsNaN(bytes) || double.IsInfinity(bytes))return "—";
            double value=bytes/1024;int unit=0;
            while(value>=1023.5 && unit<Units.Length-1){value/=1024;unit++;}
            string format=value>=100?"0":value>=10?"0.0":"0.00";
            return value.ToString(format,CultureInfo.InvariantCulture)+" "+Units[unit];
        }
    }

    internal sealed class Sampler
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint length,load;
            public ulong totalPhysical,availablePhysical,totalPage,availablePage,totalVirtual,availableVirtual,extended;
        }

        // MIB_IF_ROW2 (netioapi.h) uses fixed UTF-16 name buffers and 8-byte-aligned counters.
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct IfRow
        {
            public ulong luid; public uint index; public Guid guid;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=257)]public string alias;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=257)]public string description;
            public uint addressLength;
            [MarshalAs(UnmanagedType.ByValArray,SizeConst=64)]public byte[] addresses;
            public uint mtu,type,tunnel,media,physical,access,direction;
            public byte flags;
            public uint status,adminStatus,mediaConnectState;
            public Guid network;
            public uint connection;
            public ulong txLink,rxLink;
            public ulong rx,inUcast,inNUcast,inDiscards,inErrors,inUnknown,inUcastBytes,inMulticastBytes,inBroadcastBytes;
            public ulong tx,outUcast,outNUcast,outDiscards,outErrors,outUcastBytes,outMulticastBytes,outBroadcastBytes,outQLen;
        }
        [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
        [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref MemoryStatus data);
        [DllImport("iphlpapi.dll")]static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")]static extern void FreeMibTable(IntPtr table);

        internal struct Link
        {
            internal ulong Id,Tx,Rx;
            internal bool Hardware;
        }
        // Read the six counters/flags directly. Marshaling every MIB_IF_ROW2 also copies
        // descriptions, aliases and physical addresses for all disconnected adapters.
        static int Offset(string field)=>Marshal.OffsetOf<IfRow>(field).ToInt32();
        static readonly int Size=Marshal.SizeOf<IfRow>(),Status=Offset(nameof(IfRow.status)),
            Flags=Offset(nameof(IfRow.flags)),Type=Offset(nameof(IfRow.type)),Luid=Offset(nameof(IfRow.luid)),
            Transmit=Offset(nameof(IfRow.tx)),Receive=Offset(nameof(IfRow.rx));
        readonly List<Link> active=new List<Link>();
        List<Link> Links()
        {
            if(GetIfTable2(out var table)!=0)return null;
            try
            {
                active.Clear();
                int length=Marshal.ReadInt32(table);
                for(int i=0;i<length;i++)
                {
                    var row=IntPtr.Add(table,8+i*Size);
                    if(Marshal.ReadInt32(row,Status)!=1)continue;
                    int flags=Marshal.ReadByte(row,Flags),type=Marshal.ReadInt32(row,Type);
                    if((flags&2)!=0 || type==24 || type==131)continue;
                    active.Add(new Link{Id=(ulong)Marshal.ReadInt64(row,Luid),Tx=(ulong)Marshal.ReadInt64(row,Transmit),
                        Rx=(ulong)Marshal.ReadInt64(row,Receive),Hardware=(flags&1)!=0});
                }
                return active;
            }
            finally {FreeMibTable(table);}
        }

        ulong lastTotal,lastIdle;
        long lastTicks;
        Dictionary<ulong,Link> previous=new Dictionary<ulong,Link>(),current=new Dictionary<ulong,Link>();
        internal int AdapterCount {get;private set;}
        internal int UpdateCpu(ulong idle,ulong kernel,ulong user)
        {
            ulong total=kernel+user;
            int percentage=-1;
            if(lastTotal>0 && total>lastTotal && idle>=lastIdle)
                percentage=(int)Math.Max(0,Math.Min(100,Math.Round(100-100.0*(idle-lastIdle)/(total-lastTotal))));
            lastTotal=total;lastIdle=idle;return percentage;
        }
        internal void UpdateNetwork(List<Link> links,long now,ref MeterReading sample)
        {
            if(links==null){sample.Upload=sample.Download=-1;return;}
            bool physical=false;
            for(int i=0;i<links.Count;i++)if(links[i].Hardware){physical=true;break;}
            double seconds=(now-lastTicks)/(double)Stopwatch.Frequency;
            double tx=0,rx=0;
            current.Clear();
            for(int i=0;i<links.Count;i++)
            {
                var link=links[i];
                if(physical && !link.Hardware)continue;
                current[link.Id]=link;
                if(seconds<=0 || seconds>15 || !previous.TryGetValue(link.Id,out Link before))continue;
                if(link.Tx>=before.Tx)tx+=link.Tx-before.Tx;
                if(link.Rx>=before.Rx)rx+=link.Rx-before.Rx;
            }
            sample.Upload=seconds>0?tx/seconds:0;
            sample.Download=seconds>0?rx/seconds:0;
            AdapterCount=current.Count;
            var spare=previous;previous=current;current=spare;lastTicks=now;
        }
        internal MeterReading Read()
        {
            var memory=new MemoryStatus{length=(uint)Marshal.SizeOf(typeof(MemoryStatus))};
            var sample=new MeterReading{Cpu=-1,Memory=-1};
            if(GlobalMemoryStatusEx(ref memory) && memory.totalPhysical>0)
                sample.Memory=(int)Math.Round(100.0*(memory.totalPhysical-memory.availablePhysical)/memory.totalPhysical);
            if(GetSystemTimes(out var idle,out var kernel,out var user))
                sample.Cpu=UpdateCpu(idle,kernel,user);
            UpdateNetwork(Links(),Stopwatch.GetTimestamp(),ref sample);
            return sample;
        }
    }
}
