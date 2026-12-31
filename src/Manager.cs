using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Qige
{
    internal sealed partial class Manager : IDisposable
    {
        internal State Data;
        internal Storage Store;
        internal Dictionary<string,Entry> Live;
        internal MonitorArea Area;
        internal IconSpacing SystemSpacing;
        internal ExplorerLayout.ViewState View=new ExplorerLayout.ViewState();
        IntPtr viewList;
        DateTime shellActionUntil;
        string[] shellSelection;
        internal Size Pitch=>Data.Spacing.Resolve(SystemSpacing);
        internal bool Active=>host?.Attached==true;
        internal bool Conflict,Demo,Exiting;
        internal bool CanUndo=>undo.Count>0;
        internal bool FileUndoPending=>fileDepth.Count>0 && fileDepth.Last()==undo.Count;
        readonly List<int> fileDepth=new List<int>();
        internal Dashboard Panel;
        internal TaskbarMonitor Monitor;
        readonly List<Layout> undo=new List<Layout>();
        readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
        readonly System.Collections.Concurrent.ConcurrentQueue<RenamedEventArgs> renamed=
            new System.Collections.Concurrent.ConcurrentQueue<RenamedEventArgs>();
        readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
        int dirty,ticks,failedSync;
        bool busy,refreshForDpi,refreshForArea,refreshAfterRename;
        bool Interacting=>desktop?.Interacting==true || Panel?.Preview.Interacting==true;
        DesktopHost host;
        Board desktop;
        Forms.NotifyIcon tray;
        Forms.ToolStripMenuItem trayEnable;
        RegisteredWaitHandle showWait,newWait;
        internal Manager(Storage store,MonitorArea area,IEnumerable<Entry> sample=null)
        {
            Store=store;Area=area;Demo=sample!=null;
            if(!Demo)
            {
                var initial=ExplorerLayout.ReadView();
                if(initial!=null){View=initial;viewList=Native.ShellList();}
            }
            SystemSpacing=View.Spacing??IconSpacing.Fallback(area.Dpi);
            Conflict=!Demo && Catalog.TencentRunning();
            Data=Demo?null:store.Load();
            Live=(sample??Catalog.Scan()).ToDictionary(e=>e.Key,Layout.Keys);
            if(Data==null)
            {
                Data=new State{ Current=Layout.Create(Area.DipWidth,Area.DipHeight) };
                if(!Demo)
                {
                    try
                    {
                        var original=ExplorerLayout.Capture(Area,Live.Values,View);
                        if(original!=null && original.Recognized>0)
                        {
                            Data.History.Add(new Snapshot{Name="Windows 桌面（首次导入）",CreatedUtc=DateTime.UtcNow,Layout=original.Layout});
                            Data.Current=original.Layout.Copy();
                        }
                    }
                    catch(Exception e){Storage.Log(e);}
                }
                Data.Current.Organize(Live.Values,false);
                if(View.Auto)Data.Current.ArrangeLoose(Live);
                if(!Demo)Store.Write(Data);
            }
            else
            {
                bool recovered=Store.Recovered;
                if(Data.Current.Reconcile(Live.Values)>0 || recovered)Store.Write(Data);
                if(recovered)MessageBox.Show("已从上一次的备份恢复布局，损坏的文件已单独保留。","栖格桌面");
            }
        }

        internal void Start(bool startup,bool create,EventWaitHandle show,EventWaitHandle add)
        {
            var dispatcher=Dispatcher.CurrentDispatcher;
            if(show!=null)showWait=ThreadPool.RegisterWaitForSingleObject(show,(s,t)=>{if(!Exiting)dispatcher.BeginInvoke(new Action(()=>{if(!Exiting)Show();}));},null,-1,false);
            if(add!=null)newWait=ThreadPool.RegisterWaitForSingleObject(add,(s,t)=>{if(!Exiting)dispatcher.BeginInvoke(new Action(()=>{if(!Exiting){if(!Active)Show();Create();}}));},null,-1,false);
            if(!Demo)
            {
                tray=new Forms.NotifyIcon {Icon=System.Drawing.Icon.ExtractAssociatedIcon(Integration.Exe),Text="栖格桌面",Visible=true};
                tray.DoubleClick+=(s,e)=>Show();
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("打开栖格桌面",null,(s,e)=>Show());
                trayEnable=new Forms.ToolStripMenuItem("启用桌面",null,(s,e)=>Toggle());
                menu.Items.Add(trayEnable);menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("新建格子",null,(s,e)=>{if(!Active)Show();Create();});
                menu.Items.Add("一键整理",null,(s,e)=>{if(!Active)Show();Organize();});
                menu.Items.Add("保存布局",null,(s,e)=>SaveAs());
                menu.Items.Add("布局记录",null,(s,e)=>History());
                menu.Items.Add("设置中心",null,(s,e)=>Settings());
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("退出栖格桌面",null,(s,e)=>Quit());
                tray.ContextMenuStrip=menu;
                Monitor=new TaskbarMonitor();
                Monitor.Configure(Data.Monitor);
                SyncWatchers();
                poll.Tick+=Tick;poll.Start();
                if(Data.Enabled && !Conflict)Attach(false);
            }
            if(!startup || Demo)Show();
            if(create)Create();
        }

        internal void QueueRefresh()=>Interlocked.Exchange(ref dirty,1);
        internal void ExpectShellAction(string[] paths)
        {
            shellSelection=paths;
            shellActionUntil=DateTime.UtcNow.AddSeconds(3);
        }
        internal void RefreshAfterFileAction()
        {
            if(Exiting || Demo || !Active)return;
            // Do not wait for the polling timer after a synchronous file operation.
            // The normal watcher still picks up asynchronous shell completions.
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(()=>{if(!Exiting && Active)RefreshFiles(false);}));
        }
        void Changed(object sender,FileSystemEventArgs args){Catalog.NotifyChanged(args.FullPath);QueueRefresh();}

        internal void FileRenamed(Entry item,string leaf)
        {
            string prefix=item.Key.StartsWith("public:",StringComparison.OrdinalIgnoreCase)?"public:":"user:";
            var key=prefix+leaf;
            ReplaceKeys(new Dictionary<string,string>(Layout.Keys){{item.Key,key}});
            // A second rename can arrive before the first directory refresh.
            // Start its chain at the name that the shell already confirmed.
            Live.Remove(item.Key);
            Live[key]=new Entry{Key=key,Label=leaf,Kind=item.Kind,Path=Path.Combine(Path.GetDirectoryName(item.Path),leaf)};
            refreshAfterRename=true;
            RecordFileAction();Persist();QueueRefresh();
        }
        internal void ReplaceKeys(Dictionary<string,string> map)
        {
            void Update(Layout layout)
            {
                var targets=new HashSet<string>(Layout.Keys);
                foreach(var slot in layout.Slots)
                    if(map.TryGetValue(slot.Key,out var key))targets.Add(key);
                layout.Slots.RemoveAll(s=>targets.Contains(s.Key) && !map.ContainsKey(s.Key));
                foreach(var slot in layout.Slots)
                    if(map.TryGetValue(slot.Key,out var key))slot.Key=key;
            }
            Update(Data.Current);
            foreach(var state in undo)Update(state);
        }
        async void Tick(object sender,EventArgs args)
        {
            if(Exiting || busy)return;
            busy=true;
            try
            {
                ++ticks;
                // Changes from an Explorer window need not trigger a desktop watcher.
                // Keep shell calls off the UI thread, and update just the bin in each view.
                if((ticks%2==0 || Volatile.Read(ref dirty)!=0) && (Active || Panel!=null) &&
                   Live.TryGetValue(Catalog.RecycleBinKey,out var bin))
                {
                    int index=await Task.Run(()=>Catalog.ShellIconIndex(bin.Path));
                    if(Exiting)return;
                    if(!Interacting && Catalog.UpdateRecycleBin(bin,index))
                    {
                        desktop?.RefreshRecycleBin(bin);
                        Panel?.Preview.RefreshRecycleBin(bin);
                    }
                }
                if(ticks%4==0)
                {
                    var now=await Task.Run(()=>Catalog.TencentRunning());
                    if(Exiting)return;
                    if(now!=Conflict)
                    {
                        Conflict=now;
                        if(now && host!=null){Detach();Note("检测到腾讯桌面整理，已暂停");}
                        Panel?.UpdateStatus();
                    }
                }
                if(ticks%5==0 || resetWatchers!=0)SyncWatchers();
                if(Interlocked.Exchange(ref dirty,0)==1 || ticks%90==0 || (retryScan && ticks%5==0))RefreshFiles(false);
                if(!Interacting)FlushDrops();
                MonitorArea current;
                try{current=Native.Main();}catch(InvalidOperationException){return;}
                if(!Area.Equals(current))
                {
                    desktop?.CancelGeometryInteraction();
                    Panel?.Preview.CancelGeometryInteraction();
                    viewList=IntPtr.Zero;
                    refreshForDpi|=current.Dpi!=Area.Dpi;
                    refreshForArea=true;
                    Area=current;Panel?.FitMonitor();Panel?.UpdateStatus();
                }
                if(refreshForArea && !Interacting)
                {
                    if(refreshForDpi)Catalog.RefreshIcons();
                    ReadSpacing(refreshForDpi);
                    refreshForArea=refreshForDpi=false;
                    Paint();
                }
                if(!Data.Enabled || Conflict)return;
                if(host==null) {if(ticks%4==0)Attach(false);return;}
                if(ticks%5==0 && !Interacting)RefreshExplorerView();
                try {host.Sync(Area);failedSync=0;}
                catch(Exception ex)
                {
                    if(failedSync++==0)Storage.Log(ex);
                    Detach();Note("正在等待桌面就绪");
                }
            }
            finally {busy=false;}
        }

        internal void RefreshFiles(bool force)
        {
            if(Demo)return;
            // Defer file watcher redraws until the drag or IME composition has finished.
            if(!force && Interacting)
            {Interlocked.Exchange(ref dirty,1);return;}
            if(force){SyncWatchers();Catalog.RefreshIcons();}
            var next=Catalog.Scan(Live.Values,out bool iconsChanged,out bool incomplete).ToDictionary(e=>e.Key,Layout.Keys);
            retryScan=incomplete;
            bool complete=!incomplete && !rootsChanged;
            if(!incomplete)rootsChanged=false;
            bool relabeled=!incomplete && ApplyRenames(next);
            bool changed=next.Count!=Live.Count || next.Any(p=>!Live.TryGetValue(p.Key,out var old) || old.Label!=p.Value.Label ||
                old.Kind!=p.Value.Kind || !Layout.Keys.Equals(old.Path,p.Value.Path));
            if(!complete)shellSelection=null;
            if(shellSelection!=null && (changed || DateTime.UtcNow>=shellActionUntil))
            {
                if(changed && DateTime.UtcNow<shellActionUntil &&
                    (shellSelection.Length==0 ? next.Count>Live.Count :
                     Live.Any(p=>!next.ContainsKey(p.Key) && shellSelection.Contains(p.Value.Path,Layout.Keys))))
                    RecordFileAction();
                shellSelection=null;
            }
            bool spacingChanged=(force || ticks%90==0) && ReadSpacing();
            if(!changed && !force && !spacingChanged && !iconsChanged && !relabeled && !refreshAfterRename)return;
            refreshAfterRename=false;
            if(ReconcileDesktop(next,complete) || relabeled)Persist();
            Catalog.Prune(next.Values);
            Paint();
            if(force)Note("已刷新桌面");
        }
        void Paint()
        {
            desktop?.Draw();
            Panel?.Preview.Draw();Panel?.UpdateStatus();
        }
        bool ReadSpacing(bool reset=false)
        {
            if(Demo)return false;
            var old=Pitch;
            SystemSpacing=ExplorerLayout.ReadSpacing()??(reset?IconSpacing.Fallback(Area.Dpi):SystemSpacing);
            return Pitch!=old;
        }
        internal void RefreshExplorerView()
        {
            if(Demo || Exiting || Interacting)return;
            var list=Native.ShellList();
            if(list==IntPtr.Zero)return;
            var next=ExplorerLayout.ReadView();
            if(next==null || Native.ShellList()!=list)return;
            // The first state after a display change or an Explorer restart is
            // a baseline, not an instruction to reorganize a saved desktop.
            bool same=list==viewList;
            viewList=list;
            string[] sorted=null;
            if(same && ((!View.Auto && next.Auto) || (next.Sort!=null && next.Sort!=View.Sort)))
            {
                try {sorted=ExplorerLayout.OrderedPaths();}
                catch(Exception ex) when(ex is System.Runtime.InteropServices.COMException ||
                    ex is System.Runtime.InteropServices.InvalidComObjectException || ex is InvalidCastException){return;}
            }
            ApplyExplorerView(next,sorted,same);
        }
        internal void ApplyExplorerView(ExplorerLayout.ViewState next,string[] sorted=null,bool allowArrange=true)
        {
            var old=View;
            var pitch=Pitch;
            View=next;SystemSpacing=next.Spacing??SystemSpacing;
            bool arrange=!old.Auto && next.Auto;
            if(allowArrange && (arrange || sorted!=null))
            {
                var order=new Dictionary<string,int>(Layout.Keys);
                if(sorted!=null)for(int i=0;i<sorted.Length;i++)order[sorted[i]]=i;
                ResetView();
                Change(m=>m.ArrangeLoose(Live,order));
            }
            else if(old.Hidden!=next.Hidden || old.Align!=next.Align || old.Auto!=next.Auto ||
                    old.Size!=next.Size || pitch!=Pitch)
            {
                ResetView();Paint();
            }
        }
        internal void ApplySpacing()
        {
            ResetView();Paint();
        }
        bool? arrowPreview;
        internal bool HideShortcutArrows=>arrowPreview??Data.HideShortcutArrows;
        internal void PreviewShortcutArrows(bool? hidden)
        {
            // A desktop refresh can persist a layout while Settings is open.
            // Keep the preview out of that write until the user saves.
            bool previous=HideShortcutArrows;
            arrowPreview=hidden;
            if(previous!=HideShortcutArrows && !Exiting)Paint();
        }
        bool Persist()
        {
            if(Demo)return true;
#if QIGE_TEST
            Store.Write(Data);return true;
#else
            try {Store.Write(Data);return true;}
            catch(Exception ex)
            {
                Storage.Log(ex);
                MessageBox.Show("未能保存布局。\n"+ex.Message,"栖格桌面",MessageBoxButton.OK,MessageBoxImage.Warning);
                return false;
            }
#endif
        }
        // Each shell operation remembers the number of older layout changes.
        // Explicit layout undo in the dashboard leaves Explorer's undo stack intact.
        internal void RecordFileAction()
        {
            shellSelection=null;
            fileDepth.Add(undo.Count);
            if(fileDepth.Count>128)fileDepth.RemoveAt(0);
        }
        internal void ConsumeFileUndo()
        {
            shellSelection=null;
            if(fileDepth.Count>0)fileDepth.RemoveAt(fileDepth.Count-1);
        }
        void Remember(Layout before)
        {
            shellSelection=null;
            undo.Add(before);
            if(undo.Count<=32)return;
            undo.RemoveAt(0);
            for(int i=0;i<fileDepth.Count;i++)fileDepth[i]=Math.Max(0,fileDepth[i]-1);
        }
        internal void Change(Action<Layout> update,string note=null,bool preservePositions=true,bool remember=true)
        {
            var before=Data.Current.Copy();
            try
            {
                update(Data.Current);
                if(preservePositions)
                {
                    IconGrid.KeepLoosePositions(before,Data.Current,Area,Pitch,View.Auto);
                    if(View.Auto && LooseItemsChanged(before,Data.Current))Data.Current.ArrangeLoose(Live);
                }
                Data.Current.Validate();
                if(!Persist()){Data.Current=before;Paint();return;}
                if(remember)Remember(before);
                Paint();Note(note);
            }
            catch
            {
                Data.Current=before;Paint();throw;
            }
        }
        void ResetView(){Panel?.Preview.ResetView();desktop?.ResetView();}
        internal void Undo()
        {
            if(!CanUndo)return;
            shellSelection=null;
            var before=Data.Current;
            Data.Current=undo.Last();Data.Current.Reconcile(Live.Values);
            if(!Persist()){Data.Current=before;return;}
            undo.RemoveAt(undo.Count-1);
            for(int i=fileDepth.Count-1;i>=0 && fileDepth[i]>undo.Count;i--)fileDepth[i]=undo.Count;
            ResetView();Paint();Note("已撤销上一步");
        }
        internal void Note(string text)
        {
            if(string.IsNullOrEmpty(text))return;
            if(Panel?.IsVisible==true)Panel.ShowMessage(text);
            else if(tray!=null)tray.ShowBalloonTip(1500,"栖格桌面",text,Forms.ToolTipIcon.Info);
        }
        internal void Organize()
        {
            RefreshFiles(false);ResetView();
            Change(m=>m.Organize(Live.Values,Data.GroupApps),"已按类型整理，手动格子保持不变");
        }
        internal void Create(IEnumerable<string> keys=null,int? x=null,int? y=null,Board source=null)
        {
            var target=source??(Panel?.IsVisible==true && Panel.WindowState!=WindowState.Minimized?Panel.Preview:desktop);
            desktop?.EndTitleEdit(true);
            Panel?.Preview.EndTitleEdit(true);
            var next=Data.Current.Copy();
            var box=next.Add("新建格子",4,3,x,y);
            if(box==null)
            {
                MessageBox.Show("主屏没有可放下格子的连续空间。请缩小或解散部分格子。","栖格桌面");return;
            }
            if(keys!=null)next.Move(keys.Where(k=>Live.ContainsKey(k)),box.Id);
            Change(m=>Data.Current=next);
            if(Data.Current==next)target?.BeginRename(box,true);
        }
        internal void Rename(Box box,string name,bool justCreated)
        {
            var title=name.Trim();
            if(title.Length==0 || title.Length>64 || title==box.Title || !Data.Current.Boxes.Contains(box))return;
            // Creation and its first title are one undo step. Keep all mouse targets alive on blur.
            var before=justCreated?null:Data.Current.Copy();
            var previous=box.Title;
            box.Title=title;
            if(!Persist()){box.Title=previous;return;}
            if(before!=null)Remember(before);
            desktop?.RefreshTitle(box);
            Panel?.Preview.RefreshTitle(box);
            Panel?.UpdateStatus();
        }
        internal void Dissolve(Box box)
        {
            if(MessageBox.Show("解散「"+box.Title+"」并将其中的图标移到桌面左侧？\n文件将保留在原位置。","解散格子",
                MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)
                Change(m=>m.Dissolve(box),"已解散格子");
        }
        internal void SaveAs()
        {
            string title=Ui.Prompt(Panel,"保存布局","桌面 "+DateTime.Now.ToString("MM-dd HH.mm"),"保存");
            if(title==null)return;
            RefreshFiles(false);
            Data.SaveAs(title);
            if(!Persist()){Data.History.RemoveAt(0);return;}
            Panel?.UpdateStatus();Note("已保存「"+title+"」");
        }
        internal void Restore(Snapshot shot)
        {
            RefreshFiles(false);
            int missing=shot.Layout.Slots.Count(s=>!Live.ContainsKey(s.Key));
            int added=Live.Keys.Count(k=>shot.Layout.Find(k)==null);
            ResetView();
            Change(m=>Data.Restore(shot,Live.Values),"已还原，保留 "+missing+" 个空位，新增 "+added+" 项",preservePositions:false);
        }
        internal void Forget(Snapshot shot)
        {
            int index=Data.History.IndexOf(shot);
            if(index<0)return;
            Data.History.RemoveAt(index);if(!Persist())Data.History.Insert(index,shot);
            Panel?.UpdateStatus();
        }
        internal void Settings()
        {
            if(ReadSpacing())Paint();
            Dialogs.Settings(this);
        }
        internal void History()=>Dialogs.History(this);
        internal void Show()
        {
            if(Panel==null)Panel=new Dashboard(this);
            Panel.Present();
        }
        void Detach()
        {
            viewList=IntPtr.Zero;
            host?.Dispose();host=null;desktop=null;
            if(trayEnable!=null)trayEnable.Text="启用桌面";
            Panel?.UpdateStatus();
        }
        bool Attach(bool manual)
        {
            if(Demo || Conflict)return false;
            try
            {
                Area=Native.Main();
                if(host==null)host=new DesktopHost(()=>{
                    var next=ExplorerLayout.ReadView();
                    if(next!=null){View=next;SystemSpacing=next.Spacing??SystemSpacing;}
                    else View.Hidden=Rescue.IconsHiddenByChoice();
                    viewList=next==null?IntPtr.Zero:Native.ShellList();
                    return desktop=new Board(this,true);
                });
                host.Sync(Area);
                failedSync=0;
                if(trayEnable!=null)trayEnable.Text="暂停桌面";
                Panel?.UpdateStatus();return true;
            }
            catch(Exception ex)
            {
                Detach();
                if(failedSync++==0 || manual)Storage.Log(ex);
                if(manual)MessageBox.Show("系统桌面已保留。\n"+ex.Message,"无法启用栖格桌面");
                return false;
            }
        }

        internal void Toggle()
        {
            if(Demo)return;
            if(Active)
            {
                Data.Enabled=false;Detach();Persist();Show();Note("已恢复系统桌面");return;
            }
            Conflict=Catalog.TencentRunning();
            if(Conflict)
            {
                MessageBox.Show("请先从系统托盘退出腾讯桌面整理。退出后再次点击「启用桌面」，即可避免两个程序同时管理图标。","栖格桌面");
                return;
            }
            RefreshFiles(false);
            if(Attach(true))
            {
                Data.Enabled=true;
                if(!Persist()){Data.Enabled=false;Detach();return;}
                Panel?.Close();Note("已启用主屏桌面。双击托盘图标打开管理窗口。");
            }
        }
        internal void Quit()
        {
            if(Exiting)return;
            Dispose();Application.Current.Shutdown();
        }
        public void Dispose()
        {
            if(Exiting)return;
            Exiting=true;poll.Stop();
            showWait?.Unregister(null);showWait=null;
            newWait?.Unregister(null);newWait=null;
            Monitor?.Dispose();
            foreach(var watcher in watchers)watcher.Dispose();
            Detach();
            if(tray!=null){tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();tray=null;}
        }
    }
}
