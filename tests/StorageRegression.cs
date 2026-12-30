using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Qige
{
    internal static partial class Tests
    {
        static void StorageRegression(string dir)
        {
            string scratch=Path.Combine(dir,"storage-"+Guid.NewGuid().ToString("N"));
            var store=new Storage(scratch);
            string primary=store.FileName,backup=primary+".bak",damaged=primary+".damaged";
            bool Refused(Action action)
            {
                try{action();return false;}
                catch(IOException){return true;}
                catch(UnauthorizedAccessException){return true;}
            }
            try
            {
                Check(store.Load()==null && !store.Recovered,"first use should have no existing layout");
                var profile=new State{Current=Layout.Create(1200,780)};
                profile.SaveAs("old");store.Write(profile);
                profile.SaveAs("latest");store.Write(profile);
                var latest=File.ReadAllBytes(primary);
                var prior=File.ReadAllBytes(backup);
                using(var held=File.Open(primary,FileMode.Open,FileAccess.Read,FileShare.None))
                {
                    var release=new Thread(()=>{Thread.Sleep(80);held.Dispose();});
                    release.Start();
                    try
                    {
                        var read=store.Load();
                        Check(!store.Recovered && read.History[0].Name=="latest","temporary lock returned old backup");
                    }
                    finally{release.Join();}
                }
                using(var held=File.Open(primary,FileMode.Open,FileAccess.Read,FileShare.None))
                    Check(Refused(()=>store.Load()) && !store.Recovered,"exclusive lock mistaken for corruption");
                Check(Refused(()=>store.Write(profile)) && File.ReadAllBytes(primary).SequenceEqual(latest) &&
                    File.ReadAllBytes(backup).SequenceEqual(prior) && !File.Exists(damaged),"failed load allowed overwrite");
                Check(store.Load().History.Count==2 && !store.Recovered,"reload after lock release");

                // A directory with the same name forces an access error without changing any ACL.
                File.Delete(primary);Directory.CreateDirectory(primary);
                try {Check(Refused(()=>store.Load()) && !store.Recovered,"inaccessible primary returned old backup");}
                finally {Directory.Delete(primary,false);}
                var recovered=store.Load();
                Check(store.Recovered && recovered.History.Count==1,"missing primary did not load backup");
                store.Write(recovered);
                Check(!store.Recovered && File.ReadAllBytes(backup).SequenceEqual(prior),"missing-file recovery consumed backup");

                const string invalid="{broken layout";
                File.WriteAllText(primary,invalid);
                recovered=store.Load();
                Check(store.Recovered && recovered.History[0].Name=="old","damaged primary did not use valid backup");
                File.WriteAllBytes(primary,latest);
                Check(Refused(()=>store.Write(recovered)) && File.ReadAllBytes(primary).SequenceEqual(latest) &&
                    !File.Exists(damaged),"recovery replaced an externally repaired primary");
                Check(store.Load().History.Count==2 && !store.Recovered,"recovery flag survived valid reload");
                File.WriteAllText(primary,invalid);
                recovered=store.Load();store.Write(recovered);
                Check(File.ReadAllText(damaged)==invalid && File.ReadAllBytes(backup).SequenceEqual(prior) &&
                    store.Load().History[0].Name=="old","recovery did not preserve the damaged file and backup");
                Console.WriteLine("PASS  layout read contention, access failure and safe backup recovery");
            }
            finally
            {
                if(Directory.Exists(scratch))
                {
                    foreach(var path in new[]{primary,backup,damaged,primary+".tmp"})File.Delete(path);
                    Directory.Delete(scratch,false);
                }
            }
        }
    }
}
