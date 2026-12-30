using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace Qige
{
    internal static partial class Tests
    {
        static void DropRegression(string dir)
        {
            const DragDropEffects all=DragDropEffects.Copy|DragDropEffects.Move|DragDropEffects.Link;
            const DragDropKeyStates ctrl=DragDropKeyStates.ControlKey,shift=DragDropKeyStates.ShiftKey;
            Check(Board.StandardGroupDrop(0,all,false) && Board.StandardGroupDrop(ctrl,all,false) &&
                Board.StandardGroupDrop(shift,all,false),"regular group drops bypassed file transfer");
            Check(!Board.StandardGroupDrop(ctrl|shift,all,false) && !Board.StandardGroupDrop(DragDropKeyStates.AltKey,all,false) &&
                !Board.StandardGroupDrop(0,all,true) && !Board.StandardGroupDrop(0,DragDropEffects.Link,false),
                "a link or right-button drop must retain native shell handling");

            string root=Path.Combine(dir,"group-drop"),personal=Path.Combine(root,"desktop"),shared=Path.Combine(root,"public");
            string a=Path.Combine(personal,"已有.txt"),b=Path.Combine(shared,"公共.lnk"),input=Path.Combine(root,"已有.txt");
            WindowsFiles.GroupTransfer Plan(params string[] paths)=>new WindowsFiles.GroupTransfer(paths,personal,shared);
            var local=Plan(a,b,a);
            Check(local.CanDrop && !local.NeedsTransfer && local.Accepted.SequenceEqual(new[]{a,b}),
                "desktop and public entries must be regrouped without moving the originals");
            Check(!Plan(root).CanDrop && !Plan(personal).CanDrop && !Plan().CanDrop &&
                !Plan("relative.txt").CanDrop && !Plan(@"C:relative.txt").CanDrop,
                "drop must reject a folder on itself, a descendant, or an empty source");
            var partial=Plan(input);
            partial.Completed(unchecked((int)0x800704C7),a);
            partial.Completed(0x00270005,a);
            partial.Completed(0,null);
            partial.Completed(0,Path.Combine(personal,"子目录","文件.txt"));
            partial.Completed(0,b);
            Check(partial.Accepted.Length==0 && !partial.Transferred,"skip/cancel included an unrelated desktop item");
            string renamed=Path.Combine(personal,"已有 (2).txt");
            partial.Completed(0,renamed);
            partial.Completed(unchecked((int)0x80004005),a);
            Check(partial.Accepted.SequenceEqual(new[]{renamed}),"partial transfer lost its successful conflict resolution");
            var mixed=Plan(b,input);
            mixed.Completed(0x00270008,renamed);
            Check(mixed.Transferred && mixed.Accepted.SequenceEqual(new[]{b,renamed}),
                "optimized move or existing public entry was lost");
            Console.WriteLine("PASS  group drop routing, desktop identity, collision results, cancellation and partial success");

            if(Environment.GetEnvironmentVariable("QIGE_DROP_SMOKE")!="1")return;
            // IFileOperation in this test build has no undo flags and uses only
            // this fresh, private fixture. Do not depend on localized copy suffixes.
            if(Directory.Exists(root))throw new InvalidOperationException("Unexpected existing drop fixture");
            string folder=Path.Combine(root,"新目录"),copyFolder=Path.Combine(personal,"新目录");
            string move=Path.Combine(root,"移动.txt"),moved=Path.Combine(personal,"移动.txt");
            try
            {
                Directory.CreateDirectory(personal);Directory.CreateDirectory(folder);
                File.WriteAllText(a,"original");File.WriteAllText(input,"incoming");
                File.WriteAllText(move,"move");File.WriteAllText(Path.Combine(folder,"nested.txt"),"child");
                var copy=Plan(input,folder);copy.Run(IntPtr.Zero,false);
                Check(copy.Accepted.Length==2 && copy.Accepted.Contains(copyFolder,Layout.Keys) &&
                    File.ReadAllText(copy.Accepted.Single(f=>!Layout.Keys.Equals(f,copyFolder)))=="incoming" &&
                    File.ReadAllText(a)=="original" && File.Exists(input) && File.Exists(Path.Combine(copyFolder,"nested.txt")),
                    "real Shell conflict or nested folder was incorrectly reported");
                var relocation=Plan(move);relocation.Run(IntPtr.Zero,true);
                Check(relocation.Accepted.SequenceEqual(new[]{moved},Layout.Keys) && !File.Exists(move) &&
                    File.ReadAllText(moved)=="move","real Shell move missing from group");
                Console.WriteLine("PASS  isolated shell copy, conflict rename, directory and move with no undo flags");
            }
            finally
            {
                foreach(string folderPath in new[]{copyFolder,folder,personal,root})
                {
                    if(!Directory.Exists(folderPath))continue;
                    foreach(string file in Directory.GetFiles(folderPath))File.Delete(file);
                    Directory.Delete(folderPath,false);
                }
            }
        }
    }
}
