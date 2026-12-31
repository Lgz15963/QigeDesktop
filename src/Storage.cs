using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Qige
{
    public sealed class Snapshot
    {
        public string Name { get; set; }
        public DateTime CreatedUtc { get; set; }
        public Layout Layout { get; set; }
    }
    public sealed class State
    {
        public int Version { get; set; } = 1;
        public Layout Current { get; set; }
        public List<Snapshot> History { get; set; } = new List<Snapshot>();
        public bool GroupApps { get; set; }
        public bool HideShortcutArrows { get; set; }
        public bool ClassicDesktopMenu { get; set; }
        public bool HardwareAcceleration { get; set; }
        public bool Enabled { get; set; }
        public MonitorSettings Monitor { get; set; }=new MonitorSettings();
        public IconSpacing Spacing { get; set; }=new IconSpacing();
        internal void Validate()
        {
            if (Version!=1 || Current==null || History==null) throw new InvalidDataException("未识别的布局版本");
            Current.Validate();
            if(Monitor==null)Monitor=new MonitorSettings();
            Monitor.Validate();
            if(Spacing==null)Spacing=new IconSpacing();
            Spacing.Validate();
            foreach(var item in History)
            {
                if(item?.Layout==null || string.IsNullOrWhiteSpace(item.Name)) throw new InvalidDataException("布局记录无效");
                item.Layout.Validate();
            }
        }
        internal void SaveAs(string name)
        {
            History.Insert(0,new Snapshot {Name=name,CreatedUtc=DateTime.UtcNow,Layout=Current.Copy()});
        }
        internal int Restore(Snapshot item,IEnumerable<Entry> live)
        {
            var next=item.Layout.Copy();
            int added=next.Reconcile(live);
            next.Validate();
            Current=next;
            return added;
        }
    }
    internal sealed class Storage
    {
        internal static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QigeDesk");
        internal readonly string FileName;
        internal bool Recovered;
        bool loadFailed;
        string damagedText;
        static JavaScriptSerializer Serializer() => new JavaScriptSerializer {MaxJsonLength=64*1024*1024};
        public Storage(string directory) {FileName=Path.Combine(directory,"layouts.json");}

        // File.Exists also returns false for some access errors. Only a confirmed
        // missing path may be treated as a first run or a missing primary copy.
        static string ReadText(string path)
        {
            for(int attempt=0;;attempt++)
            {
                try {return File.ReadAllText(path,Encoding.UTF8);}
                catch(FileNotFoundException){return null;}
                catch(DirectoryNotFoundException){return null;}
                catch(IOException ex) when((ex.HResult&0xffff)==32 || (ex.HResult&0xffff)==33)
                {
                    if(attempt>=4)throw new IOException("布局文件正被占用，原文件已保留。请稍后重试。\n"+path,ex);
                    System.Threading.Thread.Sleep(20<<attempt);
                }
            }
        }
        static State Parse(string text)
        {
            var serializer=Serializer();
            if(text.Length>serializer.MaxJsonLength)throw new IOException("布局文件超出读取上限，原文件已保留。");
            try
            {
                var data=serializer.Deserialize<State>(text);
                if(data==null)throw new InvalidDataException();
                if(data.Version>1)throw new NotSupportedException("布局由较新版本创建，请使用新版栖格桌面打开。");
                data.Validate();
                return data;
            }
            catch(Exception ex) when(ex is ArgumentException || ex is InvalidOperationException ||
                ex is FormatException || ex is InvalidCastException || ex is OverflowException)
            {throw new InvalidDataException("布局数据损坏。",ex);}
        }
        public State Load()
        {
            loadFailed=true;Recovered=false;damagedText=null;
            string primary=ReadText(FileName);
            if(primary!=null)
            {
                try
                {
                    var data=Parse(primary);
                    loadFailed=false;
                    return data;
                }
                catch(InvalidDataException){damagedText=primary;}
            }
            string backup=ReadText(FileName+".bak");
            if(backup==null && primary==null){loadFailed=false;return null;}
            try
            {
                if(backup==null)throw new InvalidDataException("备份不存在。");
                var data=Parse(backup);
                Recovered=true;loadFailed=false;
                return data;
            }
            catch(InvalidDataException ex)
            {throw new InvalidDataException("无法读取桌面布局。原文件已保留，请检查\n"+FileName,ex);}
        }
        public void Write(State state)
        {
            if(loadFailed)throw new IOException("上次读取布局失败，请重新读取后再保存。");
            state.Validate();
            string json=Serializer().Serialize(state);
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            string temp=FileName+".tmp";
            using(var fs=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
            {
                var bytes=Encoding.UTF8.GetBytes(json);
                fs.Write(bytes,0,bytes.Length);fs.Flush(true);
            }
            if (Recovered?damagedText==null:!File.Exists(FileName))File.Move(temp,FileName);
            else
            {
                // A shell reader may briefly deny delete sharing. Retry the same
                // atomic replacement only when both file names are still intact.
                string backup=FileName+(Recovered?".damaged":".bak");
                for(int attempt=0;;attempt++)
                {
                    // Another writer may have repaired or replaced the primary
                    // between reading the backup and starting the recovery.
                    if(Recovered && ReadText(FileName)!=damagedText)
                        throw new IOException("布局文件已经更改，已停止从备份还原。请重新读取。");
                    try {File.Replace(temp,FileName,backup,true);break;}
                    catch(IOException ex)
                    {
                        int code=ex.HResult&0xffff;
                        if(attempt>=4 || (code!=32 && code!=33 && code!=1175) ||
                            !File.Exists(temp) || !File.Exists(FileName))throw;
                        System.Threading.Thread.Sleep(20<<attempt);
                    }
                }
            }
            Recovered=false;damagedText=null;
        }
        public static void Log(Exception error)
        {
            try
            {
                Directory.CreateDirectory(Home);
                var log=Path.Combine(Home,"errors.log");
                if(File.Exists(log) && new FileInfo(log).Length>1024*1024)
                {
                    var old=log+".old";
                    if(File.Exists(old))File.Delete(old);
                    File.Move(log,old);
                }
                File.AppendAllText(log,DateTime.Now.ToString("s")+" "+error+"\r\n");
            }
            catch { }
        }
    }
}
