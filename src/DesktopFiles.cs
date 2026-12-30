using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Qige
{
    internal static partial class WindowsFiles
    {
        internal static string FolderPath(Entry item)=>
            item?.Kind==Kind.Folder || IsRecycleBin(item)?item.Path:Catalog.FolderLink(item);
    }

    internal sealed partial class Manager
    {
        int resetWatchers;
        bool rootsChanged,retryScan;
        string[] watchedRoots;
        void SyncWatchers()
        {
            var roots=Catalog.Roots.ToArray();
            bool reset=Interlocked.Exchange(ref resetWatchers,0)!=0;
            if(watchedRoots!=null && !watchedRoots.SequenceEqual(roots,Layout.Keys))
            {
                rootsChanged=true;
                while(renamed.TryDequeue(out _)){}
                released.Clear();
            }
            if(!reset && watchedRoots!=null && watchers.Select(w=>w.Path).SequenceEqual(roots,Layout.Keys))return;
            foreach(var w in watchers)w.Dispose();
            watchers.Clear();
            foreach(string root in roots)
            {
                FileSystemWatcher watcher=null;
                try
                {
                    watcher=new FileSystemWatcher(root);
                    watcher.NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Attributes|NotifyFilters.LastWrite;
                    watcher.Changed+=Changed;watcher.Created+=Changed;watcher.Deleted+=Changed;
                    watcher.Renamed+=(s,e)=>{Catalog.NotifyChanged(e.FullPath);renamed.Enqueue(e);QueueRefresh();};
                    watcher.Error+=(s,e)=>{Interlocked.Exchange(ref resetWatchers,1);QueueRefresh();};
                    watcher.EnableRaisingEvents=true;watchers.Add(watcher);
                }
                catch(Exception ex){watcher?.Dispose();if(watchedRoots==null || rootsChanged)Storage.Log(ex);}
            }
            watchedRoots=roots;QueueRefresh();
        }

        // Map final names to their original owners in notification order. Intermediate
        // names need never appear in a directory scan, including swaps via a temp file.
        internal static Dictionary<string,string> RenameMap(IEnumerable<string> current,Dictionary<string,Entry> next,
            IEnumerable<RenamedEventArgs> events,string personal,string shared)
        {
            var owners=current.ToDictionary(k=>k,k=>k,Layout.Keys);
            var changed=new HashSet<string>(Layout.Keys);
            foreach(var evt in events)
            {
                if(string.IsNullOrEmpty(evt.OldName) || string.IsNullOrEmpty(evt.Name))continue;
                string root=Path.GetDirectoryName(evt.FullPath);
                if(!Layout.Keys.Equals(root,Path.GetDirectoryName(evt.OldFullPath)))continue;
                string prefix=Layout.Keys.Equals(root,personal)?"user:":Layout.Keys.Equals(root,shared)?"public:":null;
                if(prefix==null)continue;
                string old=prefix+evt.OldName,key=prefix+evt.Name;
                if(!owners.TryGetValue(old,out var original))continue;
                owners.Remove(old);owners[key]=original;
                changed.Add(original);
            }
            var map=new Dictionary<string,string>(Layout.Keys);
            foreach(var pair in owners)
                if(changed.Contains(pair.Value) && next.TryGetValue(pair.Key,out var item) && pair.Value!=item.Key)
                    map.Add(pair.Value,item.Key);
            return map;
        }
        bool ApplyRenames(Dictionary<string,Entry> next)
        {
            if(renamed.IsEmpty)return false;
            var batch=new List<RenamedEventArgs>();
            while(renamed.TryDequeue(out var evt))batch.Add(evt);
            var map=RenameMap(Live.Keys,next,batch,Catalog.Personal,Catalog.Shared);
            if(map.Count==0)return false;
            ReplaceKeys(map);return true;
        }

        // Temporary documents need no permanent gaps. Keep a bounded in-memory
        // hint for Explorer undo; never displace an existing or reserved icon.
        readonly LinkedList<Slot> released=new LinkedList<Slot>();
        internal bool ReconcileDesktop(Dictionary<string,Entry> next,bool complete)
        {
            var layout=Data.Current;
            int changes=0;
            if(complete)
            {
                var history=Data.History.Select(s=>s.Layout);
                changes=layout.ReleaseRemovedFiles(Live,next,history,slot=>{
                    released.AddFirst(slot);
                    if(released.Count>256)released.RemoveLast();
                });
                if(changes>0)
                    foreach(var state in undo)state.ReleaseRemovedFiles(Live,next,history);
            }
            Live=next;
            for(var node=released.First;node!=null;)
            {
                var slot=node.Value;
                var previous=node;node=node.Next;
                if(!next.ContainsKey(slot.Key))continue;
                released.Remove(previous);
                if(layout.Find(slot.Key)!=null || (slot.BoxId!="" && layout.Group(slot.BoxId)==null))continue;
                if((slot.BoxId!="" || layout.Clear(slot.Index)) &&
                    !layout.Slots.Any(s=>s.BoxId==slot.BoxId && s.Index==slot.Index))layout.Slots.Add(slot);
                else layout.Place(new[]{slot.Key},slot.BoxId);
                changes++;
            }
            return layout.Reconcile(Live.Values)+changes>0;
        }

        static bool LooseItemsChanged(Layout before,Layout after)
        {
            var old=new HashSet<string>(before.Slots.Where(s=>s.BoxId=="").Select(s=>s.Key),Layout.Keys);
            return !old.SetEquals(after.Slots.Where(s=>s.BoxId=="").Select(s=>s.Key));
        }

        // Legacy versions didn't store the type of a missing entry. Only offer
        // recognized regular files and exclude every named layout and application.
        internal HashSet<string> UnusedFileSlots()
        {
            var result=new HashSet<string>(Layout.Keys);
            if(retryScan || rootsChanged)return result;
            foreach(var slot in Data.Current.Slots)
            {
                if(Live.ContainsKey(slot.Key) || !(slot.Key.StartsWith("user:",StringComparison.OrdinalIgnoreCase) ||
                    slot.Key.StartsWith("public:",StringComparison.OrdinalIgnoreCase)))continue;
                var kind=Entry.Classify(slot.Key.Substring(slot.Key.IndexOf(':')+1),false);
                if(kind==Kind.Document || kind==Kind.Media || kind==Kind.Archive)result.Add(slot.Key);
            }
            foreach(var snapshot in Data.History)result.ExceptWith(snapshot.Layout.Slots.Select(s=>s.Key));
            return result;
        }
        internal void ClearFileSlots(HashSet<string> candidates)
        {
            candidates.IntersectWith(UnusedFileSlots());
            if(candidates.Count==0)return;
            Change(m=>m.Slots.RemoveAll(s=>candidates.Contains(s.Key)),"已清理 "+candidates.Count+" 个文件空位");
        }

        readonly Queue<Action> drops=new Queue<Action>();
        void FlushDrops()
        {
            while(!Exiting && !Interacting && drops.Count>0)drops.Dequeue()();
        }
        internal void AcceptDrop(string[] paths,string boxId,int? index,bool fileAction)
        {
            if(Exiting || paths.Length==0)return;
            if(fileAction)RecordFileAction();
            drops.Enqueue(()=>{
                if(!Demo)RefreshFiles(false);
                if(Data.Current.Group(boxId)==null)return;
                var byPath=Live.Values.Where(e=>e.Kind!=Kind.System && e.Path!=null)
                    .ToDictionary(e=>e.Path,e=>e.Key,Layout.Keys);
                var keys=paths.Where(byPath.ContainsKey).Select(p=>byPath[p]).Distinct(Layout.Keys).ToArray();
                if(keys.Length==0)return;
                if(index.HasValue && (index<0 || index>5000000 ||
                    Data.Current.Slots.Any(s=>s.BoxId==boxId && s.Index==index)))index=null;
                Change(m=>m.Move(keys,boxId,index),remember:!fileAction);
            });
            FlushDrops();
        }
    }
}
