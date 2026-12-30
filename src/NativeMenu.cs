using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Qige
{
    internal sealed class CommandItem
    {
        internal readonly string Title;
        internal readonly Action Click;
        internal readonly string Symbol;
        internal readonly CommandItem[] Children;
        internal readonly int NativeId;
        internal CommandItem(string title,Action click,string symbol=null,CommandItem[] children=null,int nativeId=-1)
        {Title=title;Click=click;Symbol=symbol;Children=children;NativeId=nativeId;}
    }

    // Supplement Explorer's HMENU in place. Preserve Shell command IDs and release every bitmap
    // after the root menu and its child menus have been destroyed.
    internal sealed class NativeMenu : IDisposable
    {
        internal const string Label="栖格桌面整理";
        [DllImport("user32.dll")]internal static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")]internal static extern IntPtr GetSubMenu(IntPtr menu,int index);
        [DllImport("user32.dll")]static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")]static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool InsertMenu(IntPtr menu,uint position,uint flags,IntPtr id,string title);
        [DllImport("user32.dll")]static extern bool DeleteMenu(IntPtr menu,uint position,uint flags);
        [DllImport("user32.dll")]static extern uint GetMenuState(IntPtr menu,uint id,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetMenuString(IntPtr menu,int index,StringBuilder text,int length,int flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetMenuItemInfo(IntPtr menu,uint position,bool byPosition,ref ItemInfo info);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr gdi);
        [StructLayout(LayoutKind.Sequential)]
        struct ItemInfo
        {
            public uint cbSize,mask,type,state,id;
            public IntPtr submenu,checkedBmp,uncheckedBmp,data,text;
            public uint length;
            public IntPtr bitmap;
        }
        internal static string[] Titles(IntPtr menu)
        {
            return Enumerable.Range(0,Math.Max(0,GetMenuItemCount(menu))).Select(i=>{
                var s=new StringBuilder(512);GetMenuString(menu,i,s,s.Capacity,0x400);return s.ToString();
            }).ToArray();
        }
        readonly List<IntPtr> images=new List<IntPtr>();
        internal readonly Dictionary<int,Action> Actions=new Dictionary<int,Action>();
        internal readonly HashSet<IntPtr> Menus=new HashSet<IntPtr>();
        readonly int size;
        internal NativeMenu(double scale){size=Math.Max(16,(int)Math.Round(scale*16));}
        void SetImage(IntPtr menu,int index,string symbol)
        {
            using(var bitmap=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using(var g=Graphics.FromImage(bitmap))
            {
                if(symbol==null)
                {
                    using(var src=typeof(NativeMenu).Assembly.GetManifestResourceStream("Qige.ico"))
                    using(var icon=new Icon(src,size,size))g.DrawIcon(icon,new Rectangle(0,0,size,size));
                }
                else
                {
                    g.Clear(Color.FromArgb(40,157,249));
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using(var font=new Font("Segoe MDL2 Assets",size*.64f,GraphicsUnit.Pixel))
                    using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
                        g.DrawString(symbol,font,Brushes.White,new RectangleF(0,0,size,size),format);
                }
                var handle=bitmap.GetHbitmap(Color.FromArgb(0));
                images.Add(handle);
                var info=new ItemInfo{cbSize=(uint)Marshal.SizeOf(typeof(ItemInfo)),mask=0x80,bitmap=handle};
                SetMenuItemInfo(menu,(uint)index,true,ref info);
            }
        }
        void Insert(IntPtr menu,int index,CommandItem option,bool root=false)
        {
            const uint pos=0x400,submenu=0x10,separator=0x800;
            if(option==null){InsertMenu(menu,(uint)index,pos|separator,IntPtr.Zero,null);return;}
            var caption=option.Title.Replace("&","&&");
            if(option.Children!=null)
            {
                var child=CreatePopupMenu();
                if(!InsertMenu(menu,(uint)index,pos|submenu,child,caption)){DestroyMenu(child);return;}
                Menus.Add(child);
                int n=0;foreach(var item in option.Children)Insert(child,n++,item);
            }
            else
            {
                int id=0x9000+Actions.Count;
                if(!InsertMenu(menu,(uint)index,pos,new IntPtr(id),caption))return;
                Actions[id]=option.Click;
            }
            if(root || option.Symbol!=null)SetImage(menu,index,option.Symbol);
        }
        internal void Add(IntPtr menu,CommandItem[] commands,bool desktop,Func<int,string> verb)
        {
            if(commands==null || commands.Length==0)return;
            int count=GetMenuItemCount(menu);
            int index=Math.Min(desktop?6:3,count);
            if(desktop)
            {
                // An owner-drawn extension can have no text and still be a command.
                for(int i=5;i<count;i++)
                {
                    uint state=GetMenuState(menu,(uint)i,0x400);
                    if(state!=uint.MaxValue && (state&0x800)!=0 && GetSubMenu(menu,i)==IntPtr.Zero){index=i;break;}
                }
                if(Integration.Verb)
                {
                    var labels=Titles(menu);
                    for(int i=0;i<labels.Length;i++)
                    {
                        if(labels[i]!=Integration.VerbTitle)continue;
                        int id=ShellMenus.GetMenuItemID(menu,i);
                        if(id<=0 || id>0x7fff || !string.Equals(verb(id),"QigeDesk.NewBox",StringComparison.OrdinalIgnoreCase))continue;
                        if(DeleteMenu(menu,(uint)i,0x400))index=i;
                        break;
                    }
                }
            }
            Insert(menu,index,new CommandItem(Label,null,null,commands),true);
        }
        public void Dispose(){foreach(var image in images)DeleteObject(image);}
    }
}
