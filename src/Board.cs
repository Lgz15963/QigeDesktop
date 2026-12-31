using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Qige
{
    // Both the preview and the shell child render this surface. Positions are in grid units.
    internal sealed partial class Board : Grid
    {
        double CW=>GridSpacing.CellWidth;
        double CH=>GridSpacing.CellHeight;
        const double HeaderHeight=34;
        static readonly string[] Tints={"#0C192B","#133C72","#075647","#54347F","#803532"};
        static readonly string[] TintNames={"墨灰","海蓝","松绿","藤紫","陶红"};
        static readonly Brush Highlight=Ui.B("#535498FF"), Hover=Ui.B("#2AFFFFFF"), SelectionBorder=Ui.B("#A6C3DAFF"),
            RubberBorder=Ui.B("#A7D7FF"), RubberFill=Ui.B("#363E8AFF"), GuideBrush=Ui.B("#CD7EDCFF");
        static readonly DropShadowEffect TileShadow=Ui.Shadow(2.6,1,.96), TitleShadow=Ui.Shadow(2.4,1,.95), HintShadow=Ui.Shadow(3);
        readonly Manager owner;
        readonly Canvas canvas=new Canvas {Background=Brushes.Transparent,ClipToBounds=true};
        readonly Viewbox view;
        readonly StackPanel pager=Ui.Row();
        readonly Dictionary<string,Border> tiles=new Dictionary<string,Border>(Layout.Keys);
        readonly Dictionary<string,double> scroll=new Dictionary<string,double>();
        readonly Dictionary<string,Func<Point,int?>> targets=new Dictionary<string,Func<Point,int?>>();
        readonly HashSet<string> selection=new HashSet<string>(Layout.Keys);
        readonly HashSet<string> nextSelection=new HashSet<string>(Layout.Keys);
        List<(string Key,Rect Bounds)> selectable;
        Rect selectionBounds;
        string anchorKey;
        readonly TextBlock selectedCount=Ui.Text("",12,"White");
        readonly Border countBadge=new Border{Background=Ui.B("#D012223B"),CornerRadius=new CornerRadius(10),
            Padding=new Thickness(10,4,10,4),Margin=new Thickness(8),Visibility=Visibility.Collapsed,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
        Layout Model=>owner.Data.Current;
        internal IconGrid GridSpacing {get;private set;}
        internal bool Interacting=>EditingTitle || fileBusy || outgoing!=null || cancelTransform!=null || pressed!=null || rubber!=null;
        int page;
        string pressed;
        bool toggleOff;
        Point down;
        Border rubber;
        ItemDrag itemDrag;
        Vector iconOffset;
        double iconSize;
        // Explorer returns icon size in DIPs. The Viewbox scale depends on the
        // saved layout and need not be equal to the primary monitor's DPI scale.
        double NativeIconSize=>Math.Round(owner.View.Size*owner.Area.Dpi/96.0,MidpointRounding.AwayFromZero)/GridSpacing.Scale;
        bool FreePlacement=>!owner.View.Align && !owner.View.Auto;
        HashSet<string> initial;
        internal Board(Manager owner,bool desktop=false)
        {
            this.owner=owner;this.desktop=desktop;
            System.Windows.Documents.TextElement.SetFontFamily(this,Ui.Font);
            Background=Ui.B("#01000000");Focusable=true;ClipToBounds=true;
            view=new Viewbox{Child=canvas,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Top};
            Children.Add(view);
            var bg=new Border{Background=Ui.B("#BC111F36"),CornerRadius=new CornerRadius(16),Child=pager,
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,
                Padding=new Thickness(4,1,4,1),Margin=new Thickness(6),Visibility=Visibility.Collapsed};
            Children.Add(bg);
            countBadge.Child=selectedCount;Children.Add(countBadge);
            PreviewMouseDown+=(s,e)=>{CloseNativeMenu();if(EditingTitle && !titleEditor.IsMouseOver)EndTitleEdit(true);};
            MouseRightButtonUp+=(s,e)=>{
                if(EditingTitle)return;
                e.Handled=true;
                if(Interacting)return;
                Focus();SelectItems(Array.Empty<string>());
                BackgroundMenu(e.GetPosition(canvas));
            };
            MouseLeftButtonDown+=BeginSelection;
            PreviewMouseMove+=Motion;
            PreviewMouseLeftButtonUp+=Finish;
            LostMouseCapture+=(s,e)=>{if(!IsMouseCaptured){ClearRubber();EndDrag();}};
            Unloaded+=(s,e)=>CancelGeometryInteraction();
            PreviewMouseWheel+=(s,e)=>{
                if(Keyboard.Modifiers!=ModifierKeys.Control || !FileCommands || Interacting || e.Delta==0)return;
                e.Handled=SetDesktopIconSize(Math.Max(16,Math.Min(256,owner.View.Size+Math.Sign(e.Delta)*4)));
            };
            MouseWheel+=(s,e)=>{if(GridSpacing.PageCount>1){Page(e.Delta<0?1:-1);e.Handled=true;}};
            KeyDown+=Keys;
            AllowDrop=true;
            PreviewDragEnter+=(s,e)=>DesktopDrag(e,false);
            PreviewDragOver+=(s,e)=>DesktopDrag(e,false);
            PreviewDragLeave+=(s,e)=>LeaveFolder();
            PreviewDrop+=(s,e)=>DesktopDrag(e,true);
            DragOver+=(s,e)=>CheckDrop(e);
            Drop+=(s,e)=>CommitDrop(e,null,null);
            Draw();
        }

        internal static int IconShortcut(Key key,ModifierKeys modifiers)
            =>modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)?0:
                key==Key.D2?96:key==Key.D3?48:key==Key.D4?32:0;
        bool SetDesktopIconSize(int size)
        {
            if(!FileCommands || !owner.Active || size==0 || !ExplorerLayout.SetIconSize(size))return false;
            owner.RefreshExplorerView();
            return true;
        }
        void Keys(object sender,KeyEventArgs e)
        {
            if(EditingTitle || fileBusy || outgoing!=null)return;
            if(Interacting && e.Key!=Key.Escape)return;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(!Interacting && !e.IsRepeat && SetDesktopIconSize(IconShortcut(key,Keyboard.Modifiers)))
            {e.Handled=true;return;}
            if(FileCommands && !Interacting && ((key==Key.Apps && Keyboard.Modifiers==ModifierKeys.None) ||
                (key==Key.F10 && Keyboard.Modifiers==ModifierKeys.Shift)))
            {
                e.Handled=true;
                if(!e.IsRepeat)KeyboardMenu();
                return;
            }
            bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if(FileKey(e.Key,Keyboard.Modifiers,e.IsRepeat)){e.Handled=true;return;}
            if(ctrl && e.Key==Key.A)SelectItems(tiles.Keys);
            else if(ctrl && e.Key==Key.Z){if(!e.IsRepeat)owner.Undo();}
            else if(ctrl && e.Key==Key.S)owner.SaveAs();
            else if(e.Key==Key.Escape){CancelGeometryInteraction();SelectItems(Array.Empty<string>());}
            else if(e.Key==Key.F5)owner.RefreshFiles(true);
            else if(FileCommands && e.Key==Key.Enter && selection.Count==1 && owner.Live.TryGetValue(selection.First(),out var item))Catalog.Open(item);
            else if(e.Key==Key.PageDown)Page(1);
            else if(e.Key==Key.PageUp)Page(-1);
            else return;
            e.Handled=true;
        }

        void Page(int delta)
        {
            page=(page+GridSpacing.PageCount+delta)%GridSpacing.PageCount;
            selection.Clear();Draw();
        }
        internal void ResetView(){page=0;scroll.Clear();selection.Clear();anchorKey=null;}
        internal void CancelGeometryInteraction()
        {
            CloseNativeMenu();cancelTransform?.Invoke();ClearRubber();EndDrag();LeaveFolder();
        }
        bool AreaStable()
        {
            if(!owner.Active)return true;
            try{return owner.Area.Equals(Native.Main());}
            catch(InvalidOperationException){return false;}
        }
        internal void Draw()
        {
            EndTitleEdit(true);
            cancelTransform?.Invoke();ClearRubber();EndDrag();targets.Clear();
            var m=Model;
            canvas.Children.Clear();tiles.Clear();
            GridSpacing=new IconGrid(m,owner.Area,owner.Pitch,owner.View.Auto);
            canvas.Width=GridSpacing.Width;canvas.Height=GridSpacing.Height;
            if(desktop && owner.View.Hidden)
            {
                selection.Clear();PaintSelection();pager.Children.Clear();
                ((FrameworkElement)pager.Parent).Visibility=Visibility.Collapsed;
                return;
            }
            page=Math.Max(0,Math.Min(page,GridSpacing.PageCount-1));
            var byBox=new Dictionary<string,List<Slot>>(m.Boxes.Count);
            foreach(var slot in m.Slots)
            {
                if(slot.BoxId=="")
                {
                    if(GridSpacing.Locate(slot,page,out var r) && owner.Live.TryGetValue(slot.Key,out var entry))
                    {
                        if(FreePlacement)r=OffsetBounds(r,slot.OffsetX,slot.OffsetY);
                        Put(canvas,Tile(entry,r.Width-4,r.Height-4,NativeIconSize,false),r.X+2,r.Y+2);
                    }
                }
                else
                {
                    if(!byBox.TryGetValue(slot.BoxId,out var list))byBox[slot.BoxId]=list=new List<Slot>();
                    list.Add(slot);
                }
            }
            foreach(var box in m.Boxes)DrawBox(box,byBox.TryGetValue(box.Id,out var list)?list:null);
            selection.IntersectWith(tiles.Keys);
            PaintSelection();
            pager.Children.Clear();
            ((FrameworkElement)pager.Parent).Visibility=GridSpacing.PageCount>1?Visibility.Visible:Visibility.Collapsed;
            if(GridSpacing.PageCount>1)
            {
                pager.Append(Ui.Btn("",()=>Page(-1),"\uE76B","Glass","上一页"),0);
                pager.Append(Ui.Text((page+1)+" / "+GridSpacing.PageCount,12,"White"),3);
                pager.Append(Ui.Btn("",()=>Page(1),"\uE76C","Glass","下一页"),3);
            }
        }
        static void Put(Canvas parent,FrameworkElement el,double x,double y)
        {
            Canvas.SetLeft(el,x);Canvas.SetTop(el,y);parent.Children.Add(el);
        }
        void PaintSelection()
        {
            if(selection.Count==0 || (anchorKey!=null && !tiles.ContainsKey(anchorKey)))anchorKey=null;
            countBadge.Visibility=selection.Count>1?Visibility.Visible:Visibility.Collapsed;
            if(selection.Count>1)selectedCount.Text="已选 "+selection.Count+" 项";
            foreach(var p in tiles)
            {
                bool selected=selection.Contains(p.Key);
                p.Value.Background=selected?Highlight:(p.Value.IsMouseOver?Hover:Brushes.Transparent);
                p.Value.BorderBrush=selected?SelectionBorder:Brushes.Transparent;
            }
        }
        internal void SelectItems(IEnumerable<string> keys)
        {
            selection.Clear();selection.UnionWith(keys.Where(tiles.ContainsKey));
            anchorKey=selection.FirstOrDefault();PaintSelection();
        }
        internal void SelectTile(string key,ModifierKeys modifiers)
        {
            bool ctrl=(modifiers&ModifierKeys.Control)!=0,shift=(modifiers&ModifierKeys.Shift)!=0;
            var from=shift && anchorKey!=null?Model.Find(anchorKey):null;
            var to=Model.Find(key);
            toggleOff=ctrl && !shift && selection.Contains(key);
            if(from!=null && to!=null && from.BoxId==to.BoxId && tiles.ContainsKey(from.Key))
            {
                if(!ctrl)selection.Clear();
                int start=Math.Min(from.Index,to.Index),end=Math.Max(from.Index,to.Index);
                foreach(var slot in Model.Slots)
                    if(slot.BoxId==from.BoxId && slot.Index>=start && slot.Index<=end && tiles.ContainsKey(slot.Key))
                        selection.Add(slot.Key);
            }
            else
            {
                if(!ctrl && !shift && !selection.Contains(key))selection.Clear();
                selection.Add(key);anchorKey=key;
            }
            PaintSelection();
        }

        static Image TileImage(ImageSource source,double size)
        {
            var image=new Image{Source=source,Width=size,Height=size,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            return image;
        }

        internal void RefreshRecycleBin(Entry bin)
        {
            if(tiles.TryGetValue(bin.Key,out var tile) && tile.Child is StackPanel body &&
               body.Children[0] is Image image)
                image.Source=Catalog.DesktopIcon(bin,image.Width*GridSpacing.Scale,owner.HideShortcutArrows);
        }

        Border Tile(Entry entry,double w,double h,double size,bool list)
        {
            double factor=list?1:Math.Min(1,Math.Min(w/48,h/69));
            if(!list)
            {
                // A compact user-defined pitch may require a smaller icon. Never
                // scale down a native icon merely because the layout is zoomed.
                double unit=owner.Area.Dpi/96.0/GridSpacing.Scale;
                size=Math.Min(size,Math.Min(w-4,h-28*Math.Min(factor,unit)));
                if(h-size<41*factor+2)factor=Math.Min(factor,unit);
            }
            var tile=new Border{Tag=entry,Width=w,Height=h,CornerRadius=new CornerRadius(5),BorderThickness=new Thickness(1),
                Background=Brushes.Transparent,ToolTip=entry.Label+"\n"+entry.Path,ClipToBounds=true};
            var body=new StackPanel{Orientation=list?Orientation.Horizontal:Orientation.Vertical,
                Margin=list?new Thickness(6,0,6,0):new Thickness(1,6*factor,1,0),VerticalAlignment=list?VerticalAlignment.Center:VerticalAlignment.Top};
            var icon=Catalog.DesktopIcon(entry,size*GridSpacing.Scale,owner.HideShortcutArrows);
            if(icon!=null)
            {
                body.Children.Add(TileImage(icon,size));
            }
            else body.Children.Add(Ui.Glyph(entry.Kind==Kind.Folder?"\uE8B7":"\uE7C3",size,"White"));
            var name=Ui.Text(entry.Label,11.2*factor,"White");name.Effect=TileShadow;
            name.TextWrapping=list?TextWrapping.NoWrap:TextWrapping.Wrap;
            name.TextAlignment=list?TextAlignment.Left:TextAlignment.Center;
            name.Margin=list?new Thickness(10,0,0,0):new Thickness(0,4*factor,0,0);
            name.MaxWidth=Math.Max(1,list?w-size-26:w-5);
            name.MaxHeight=list?18:(h-size>=41*factor+2?31:15)*factor;name.LineHeight=15*factor;
            tile.SizeChanged+=(s,e)=>name.MaxWidth=Math.Max(1,e.NewSize.Width-(list?size+26:5));
            body.Children.Add(name);tile.Child=body;tiles[entry.Key]=tile;
            tile.MouseEnter+=(s,e)=>{if(!selection.Contains(entry.Key))tile.Background=Hover;};
            tile.MouseLeave+=(s,e)=>{if(!selection.Contains(entry.Key))tile.Background=Brushes.Transparent;};
            tile.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;Focus();
                if(e.ClickCount==2 && FileCommands){pressed=null;Catalog.Open(entry);return;}
                // A Ctrl-click toggles on release. The same press can start a copy drag.
                SelectTile(entry.Key,Keyboard.Modifiers);pressed=entry.Key;down=e.GetPosition(this);
                iconSize=size;
                iconOffset=body.Children[0].TranslatePoint(new Point(),canvas)-e.GetPosition(canvas);
                if(iconOffset.X< -size || iconOffset.X>0 || iconOffset.Y< -size || iconOffset.Y>0)
                    iconOffset=new Vector(-size/2,-size/2);
                CaptureMouse();
            };
            tile.MouseRightButtonUp+=(s,e)=>{
                e.Handled=true;
                if(Interacting)return;
                Focus();
                if(!selection.Contains(entry.Key))SelectItems(new[]{entry.Key});
                ItemMenu(entry);
            };
            return tile;
        }

        void BeginSelection(object s,MouseButtonEventArgs e)=>BeginSelection(e,"",null);
        void BeginSelection(MouseButtonEventArgs e,string boxId,ScrollViewer viewport)
        {
            if(EditingTitle)return;
            Focus();pressed=null;
            if((Keyboard.Modifiers&ModifierKeys.Control)==0)selection.Clear();
            PaintSelection();down=e.GetPosition(canvas);initial=new HashSet<string>(selection,Layout.Keys);
            selectionBounds=viewport==null?new Rect(0,0,canvas.Width,canvas.Height):
                viewport.TransformToAncestor(canvas).TransformBounds(new Rect(viewport.RenderSize));
            selectable=SelectionTiles(boxId,selectionBounds);
            rubber=new Border{BorderThickness=new Thickness(1),BorderBrush=RubberBorder,Background=RubberFill,IsHitTestVisible=false};
            Panel.SetZIndex(rubber,105);
            Put(canvas,rubber,down.X,down.Y);e.Handled=true;
            if(!CaptureMouse())ClearRubber();
        }
        internal List<(string Key,Rect Bounds)> SelectionTiles(string boxId,Rect viewport)
        {
            var result=new List<(string,Rect)>();
            foreach(var slot in Model.Slots)
            {
                if(slot.BoxId!=boxId || !tiles.TryGetValue(slot.Key,out var tile))continue;
                var bounds=tile.TransformToAncestor(canvas).TransformBounds(new Rect(tile.RenderSize));
                bounds.Intersect(viewport);
                if(!bounds.IsEmpty && bounds.Width>0 && bounds.Height>0)result.Add((slot.Key,bounds));
            }
            return result;
        }
        void ClearRubber()
        {
            if(rubber==null)return;
            canvas.Children.Remove(rubber);rubber=null;selectable=null;initial=null;nextSelection.Clear();
            if(IsMouseCaptured)ReleaseMouseCapture();
        }
        void Finish(object s,MouseButtonEventArgs e)
        {
            if((itemDrag!=null || rubber!=null) && !AreaStable()){CancelGeometryInteraction();e.Handled=true;return;}
            if(itemDrag!=null)
            {
                var point=e.GetPosition(canvas);
                EndDrag();e.Handled=true;
                MoveAt(OrderedKeys(),point);return;
            }
            if(pressed!=null && toggleOff)
            { selection.Remove(pressed);PaintSelection(); }
            else if(pressed!=null && Keyboard.Modifiers==ModifierKeys.None)
            { selection.Clear();selection.Add(pressed);PaintSelection(); }
            ClearRubber();EndDrag();
        }
        void EndDrag()
        {
            if(pressed==null && itemDrag==null)return;
            itemDrag?.Remove();
            pressed=null;itemDrag=null;toggleOff=false;
            if(IsMouseCaptured)ReleaseMouseCapture();
        }
        Box BoxAt(Point p)
        {
            double x=p.X/CW,y=p.Y/CH;
            foreach(var b in Model.Boxes)
                if(b.Contains(x,y) && (!b.Collapsed || p.Y-b.Y*CH<39))return b;
            return null;
        }
        internal void MoveAt(string[] keys,Point p,ModifierKeys? modifiers=null)
        {
            if(p.X<0 || p.Y<0 || p.X>=canvas.Width || p.Y>=canvas.Height || keys.Length==0)return;
            var folder=FileTarget(p);
            if(folder!=null && !keys.Contains(folder.Key,Layout.Keys))
            {
                DropFiles(keys,folder,p,modifiers??Keyboard.Modifiers);
                return;
            }
            PlaceIcons(keys,p);
        }
        void PlaceIcons(string[] keys,Point p)
        {
            var box=BoxAt(p);
            int? to=null;
            if(box!=null && targets.TryGetValue(box.Id,out var locate))to=locate(p);
            Relocate(keys,box,to,p);
        }
        void Motion(object sender,MouseEventArgs e)
        {
            if(e.LeftButton!=MouseButtonState.Pressed){ClearRubber();EndDrag();return;}
            if(rubber!=null)
            {
                var area=new Rect(down,e.GetPosition(canvas));
                area.Intersect(selectionBounds);
                if(area.IsEmpty)return;
                Canvas.SetLeft(rubber,area.Left);Canvas.SetTop(rubber,area.Top);rubber.Width=area.Width;rubber.Height=area.Height;
                nextSelection.Clear();nextSelection.UnionWith(initial);
                foreach(var tile in selectable)
                    if(area.IntersectsWith(tile.Bounds))nextSelection.Add(tile.Key);
                if(!selection.SetEquals(nextSelection))
                {
                    selection.Clear();selection.UnionWith(nextSelection);
                    PaintSelection();
                }
                return;
            }
            if(pressed==null || (itemDrag==null && (e.GetPosition(this)-down).Length<3))return;
            if(HandOffDrag())return;
            if(itemDrag==null)itemDrag=new ItemDrag(this,Catalog.DesktopIcon(owner.Live[pressed],iconSize*GridSpacing.Scale,
                owner.HideShortcutArrows),iconSize,iconOffset);
            itemDrag.Move(e.GetPosition(canvas));
        }

        string[] Dragged(IDataObject data)
        {
            if(data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                var keys=new HashSet<string>(paths,Layout.Keys);
                return owner.Live.Values.Where(i=>keys.Contains(i.Path)).Select(i=>i.Key).ToArray();
            }
            return Array.Empty<string>();
        }
        void CheckDrop(DragEventArgs e)
        {
            e.Effects=Dragged(e.Data).Length==0?DragDropEffects.None:
                ((e.AllowedEffects&DragDropEffects.Link)!=0?DragDropEffects.Link:e.AllowedEffects&DragDropEffects.Copy);
            e.Handled=true;
        }
        void CommitDrop(DragEventArgs e,Box box,int? to)
        {
            CheckDrop(e);
            if(e.Effects==DragDropEffects.None)return;
            var keys=Dragged(e.Data);
            Relocate(keys,box,to,e.GetPosition(canvas));
        }
        Rect OffsetBounds(Rect cell,double dx,double dy)
        {
            var moved=new Rect(Math.Max(0,Math.Min(canvas.Width-cell.Width,cell.X+dx*cell.Width)),
                Math.Max(0,Math.Min(canvas.Height-cell.Height,cell.Y+dy*cell.Height)),cell.Width,cell.Height);
            return GridSpacing.IsClear(moved)?moved:cell;
        }
        // Preview and mouse-up must agree, including the last partial strip.
        int? LooseTarget(Point point,ICollection<string> keys,out Rect rect,out DesktopEdge edge)
        {
            var index=GridSpacing.Hit(point,page,keys,out rect,out edge);
            if(index.HasValue && FreePlacement)
            {
                GridSpacing.Locate(index.Value,page,out var cell);
                double dx=(point.X-cell.X)/cell.Width-.5,dy=(point.Y-cell.Y)/cell.Height-.5;
                // A fallback to a neighbouring column/row must not move
                // the rectangle back on top of the occupied slot.
                if(point.X<cell.Left || point.X>=cell.Right)dx=(rect.X-cell.X)/cell.Width;
                if(point.Y<cell.Top || point.Y>=cell.Bottom)dy=(rect.Y-cell.Y)/cell.Height;
                rect=OffsetBounds(cell,dx,dy);
                edge=DesktopEdge.None;
            }
            return index;
        }
        void Relocate(string[] keys,Box box,int? to,Point p)
        {
            double dx=0,dy=0;
            DesktopEdge edge=DesktopEdge.None;
            if(box==null)
            {
                to=LooseTarget(p,keys,out var moved,out edge);
                if(!to.HasValue)return;
                if(FreePlacement)
                {
                    GridSpacing.Locate(to.Value,page,out var cell);
                    dx=(moved.X-cell.X)/cell.Width;dy=(moved.Y-cell.Y)/cell.Height;
                }
            }
            string destId=box?.Id??"";
            if(to.HasValue && keys.Length==1)
            {
                var source=Model.Find(keys[0]);
                if(source!=null && source.BoxId==destId && source.Index==to.Value && (box==null || !box.Collapsed) &&
                    (box!=null || (source.Edge==edge && (!FreePlacement ||
                        (Math.Abs(source.OffsetX-dx)<Box.Eps && Math.Abs(source.OffsetY-dy)<Box.Eps)))))return;
            }
            if(box!=null && to.HasValue)
            {
                bool occupied=Model.Slots.Any(s=>s.BoxId==box.Id && s.Index==to.Value);
                // Dropping on an existing item from a different group appends instead of ejecting it.
                if(occupied && keys.Any(k=>Model.Find(k)?.BoxId!=box.Id))to=null;
            }
            if(box!=null)scroll.Remove(box.Id);
            // An explicit drop in the extra work area must survive both the
            // loose-icon reorder and the automatic packing when leaving a box.
            bool edgeDrop=box==null && (edge!=DesktopEdge.None || GridSpacing.InExtendedArea(p));
            bool arrange=owner.View.Auto && box==null && !edgeDrop && keys.All(k=>Model.Find(k)?.BoxId=="");
            owner.Change(m=>{
                m.Move(keys,destId,to);
                if(box==null && (FreePlacement || edge!=DesktopEdge.None))
                    foreach(string key in keys)
                    {
                        var slot=m.Find(key);
                        if(slot==null || slot.BoxId!="")continue;
                        slot.OffsetX=dx;slot.OffsetY=dy;
                        if(slot.Index==to)slot.Edge=edge;
                    }
                if(arrange)m.ArrangeLoose(owner.Live);
            },preservePositions:!edgeDrop);
        }

        internal CommandItem[] BackgroundCommands(Point p)
        {
            int x=Math.Max(1,(int)(p.X/CW)),y=Math.Max(0,(int)(p.Y/CH));
            return new[]{
                new CommandItem("新建格子",()=>owner.Create(null,x,y,this),"\uE710",nativeId:0),null,
                new CommandItem("一键桌面整理",owner.Organize,"\uECA5",nativeId:1),
                new CommandItem("备份布局",owner.SaveAs,"\uE74E",nativeId:2),
                new CommandItem("还原布局",owner.History,"\uE81C",nativeId:3),null,
                new CommandItem("设置中心",owner.Settings,"\uE713",nativeId:4),
                new CommandItem("退出桌面整理",owner.Quit,"\uE7E8",nativeId:5)};
        }
        void KeyboardMenu()
        {
            var key=OrderedKeys().FirstOrDefault();
            var p=new Point(canvas.Width/2,canvas.Height/2);
            if(key!=null && tiles.TryGetValue(key,out var tile))
            {
                tile.BringIntoView();UpdateLayout();
                p=tile.TranslatePoint(new Point(tile.ActualWidth/2,tile.ActualHeight/2),canvas);
            }
            var screen=canvas.PointToScreen(p);
            var anchor=new Native.Point{X=(int)Math.Round(screen.X),Y=(int)Math.Round(screen.Y)};
            if(key==null)BackgroundMenu(p,anchor);
            else ItemMenu(owner.Live[key],anchor);
        }
        static void PreviewMenu(IEnumerable<CommandItem> commands)
        {
            MenuItem Item(CommandItem c)
            {
                if(c==null)return null;
                var item=Ui.Item(c.Title,c.Click,false,c.Symbol);
                if(c.Children!=null)foreach(var child in c.Children)item.Items.Add(Item(child));
                return item;
            }
            Ui.Popup(commands.Select(Item).ToArray());
        }
        internal void BackgroundMenu(Point p,Native.Point? anchor=null)
        {
            var commands=BackgroundCommands(p);
            if(!FileCommands){PreviewMenu(commands.Where(c=>c?.NativeId!=5));return;}
            ShellMenus.Show(this,Array.Empty<string>(),commands,!owner.Data.ClassicDesktopMenu,anchor,invoked:MenuInvoked);
        }

        void MenuInvoked(string verb,ModifierKeys modifiers)
        {
            if(!FileCommands)return;
            switch(verb.ToLowerInvariant())
            {
                case "delete":if((modifiers&ModifierKeys.Shift)==0)owner.RecordFileAction();break;
                case "paste": case "pastelink": case "createshortcut":
                    owner.RecordFileAction();break;
                case "undo":owner.ConsumeFileUndo();break;
            }
            owner.QueueRefresh();
        }
        void ItemMenu(Entry entry,Native.Point? anchor=null)
        {
            var keys=OrderedKeys();
            if(keys.Length==0)return;
            var paths=keys.Select(k=>owner.Live[k].Path).ToArray();
            var items=new List<CommandItem>{
                new CommandItem("用所选 "+keys.Length+" 项新建格子",()=>owner.Create(keys,source:this),"\uE710",nativeId:6)};
            if(Model.Boxes.Count>0)items.Add(new CommandItem("移入格子",null,"\uE8B7",
                Model.Boxes.Select(box=>new CommandItem(box.Title,()=>owner.Change(m=>m.Move(keys,box.Id),"已移入 "+box.Title))).ToArray(),7));
            if(keys.Any(k=>Model.Find(k)?.BoxId!=""))items.Add(new CommandItem("移出到桌面",()=>owner.Change(m=>m.Move(keys,"")),"\uE7F4",nativeId:8));
            if(!FileCommands){PreviewMenu(items);return;}
            if(entry.Kind!=Kind.System)items.Add(new CommandItem("打开所在位置",()=>Catalog.Locate(entry),"\uE838",nativeId:9));
            Action rename=null;
            if(FileCommands && keys.Length==1 && entry.Kind!=Kind.System)
                rename=()=>{if(owner.Live.TryGetValue(entry.Key,out var current))BeginFileRename(current);};
            ShellMenus.Show(this,paths,items.ToArray(),FileCommands && !owner.Data.ClassicDesktopMenu,
                anchor:anchor,rename:rename,invoked:MenuInvoked);
        }

        static Brush BoxBrush(Box box)
        {
            var c=(Color)ColorConverter.ConvertFromString(Tints[box.Tint]);
            c.A=(byte)(255*box.Opacity/100);
            var brush=new SolidColorBrush(c);brush.Freeze();return brush;
        }
        internal sealed class BoxFrame : Border
        {
            readonly Manager manager;
            readonly IconGrid grid;
            readonly TranslateTransform offset=new TranslateTransform();
            internal readonly Box Original;
            internal Grid Header;
            internal Action RefreshTitle;
            internal Action<Box> Display;
            internal Box Pending { get; private set; }
            static readonly Brush Valid=Ui.B("#B2FFFFFF"),Conflict=Ui.B("#EFFFBB89");
            internal BoxFrame(Manager manager,Box box,IconGrid grid)
            {this.manager=manager;this.grid=grid;Original=box;RenderTransform=offset;}
            internal Box Preview(Edge edge,Vector delta,bool snap)
            {
                var layout=manager.Data.Current;
                var candidate=BoxDrag.Preview(layout,Original,edge,delta.X,delta.Y,snap,grid);
                if(Pending==null)
                {
                    Panel.SetZIndex(this,100);
                    if(edge==Edge.Move)Child.CacheMode=new BitmapCache{SnapsToDevicePixels=true};
                }
                else if(Pending.X==candidate.X && Pending.Y==candidate.Y && Pending.W==candidate.W && Pending.H==candidate.H)
                    return Pending;
                Pending=candidate;
                BorderBrush=layout.Fits(Pending)?Valid:Conflict;
                offset.X=(Pending.X-Original.X)*grid.CellWidth;
                offset.Y=(Pending.Y-Original.Y)*grid.CellHeight;
                if(edge!=Edge.Move)Display(Pending);
                return Pending;
            }
            internal void Cancel()
            {
                if(Pending==null)return;
                offset.X=offset.Y=0;
                Child.CacheMode=null;
                Pending=null;Panel.SetZIndex(this,0);BorderBrush=Brushes.Transparent;Display(Original);
            }
            internal void Commit(Edge edge,Box next)
            {
                if(next==null || !manager.Data.Current.Boxes.Contains(Original))return;
                var dest=BoxDrag.Finish(manager.Data.Current,Original,next,edge,grid);
                if(Math.Abs(dest.X-Original.X)+Math.Abs(dest.Y-Original.Y)+Math.Abs(dest.W-Original.W)+Math.Abs(dest.H-Original.H)<Box.Eps)return;
                manager.Change(m=>m.Reshape(Original,dest.X,dest.Y,dest.W,dest.H));
            }
        }
        void DrawBox(Box box,List<Slot> boxSlots)
        {
            const double header=HeaderHeight;
            string boxId=box.Id;
            var frame=new BoxFrame(owner,box,GridSpacing){Background=BoxBrush(box),BorderBrush=Brushes.Transparent,
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3),ClipToBounds=true};
            var inner=new Grid();frame.Child=inner;
            var bar=new Grid{Height=header,VerticalAlignment=VerticalAlignment.Top,Background=Brushes.Transparent};
            var title=Ui.Text(box.Title,11.6,"White");
            title.TextAlignment=TextAlignment.Center;title.Margin=new Thickness(8,0,8,0);title.Effect=TitleShadow;
            frame.Header=bar;
            int liveCount=0;
            if(boxSlots!=null)for(int i=0;i<boxSlots.Count;i++)if(owner.Live.ContainsKey(boxSlots[i].Key))liveCount++;
            title.Text=box.Title;
            title.ToolTip=box.Title+"  ·  "+liveCount+" 项";
            frame.RefreshTitle=()=>{
                title.Text=box.Title;
                title.ToolTip=box.Title+"  ·  "+Model.Slots.Count(i=>i.BoxId==boxId && owner.Live.ContainsKey(i.Key))+" 项";
            };
            bar.Children.Add(title);
            var left=Ui.Row();left.HorizontalAlignment=HorizontalAlignment.Left;left.Margin=new Thickness(4,0,0,0);
            left.Append(Ui.Btn("",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Locked=!b.Locked;}),box.Locked?"\uE72E":"\uE785","Glass",box.Locked?"解锁位置":"锁定位置"));
            var right=Ui.Row();right.HorizontalAlignment=HorizontalAlignment.Right;right.Margin=new Thickness(0,0,4,0);
            var style=Ui.Btn("",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.List=!b.List;}),box.List?"\uE8A9":"\uE8FD","Glass",box.List?"图标视图":"列表视图");
            right.Append(style);
            right.Append(Ui.Btn("",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Collapsed=!b.Collapsed;}),box.Collapsed?"\uE70D":"\uE70E","Glass",box.Collapsed?"展开":"折叠"),1);
            right.Append(Ui.Btn("",()=>BoxMenu(box),"\uE712","Glass","格子菜单"),1);
            bar.Children.Add(left);bar.Children.Add(right);
            void Tools(bool hover)
            {
                style.Visibility=frame.Width>=196?Visibility.Visible:Visibility.Collapsed;
                left.Visibility=hover || box.Locked?Visibility.Visible:Visibility.Hidden;
                right.Visibility=hover?Visibility.Visible:Visibility.Hidden;
                // Keep the title centered as controls appear, except in very narrow boxes.
                double side=frame.Width>=196?72:52;
                title.Margin=hover?new Thickness(frame.Width>=235?side:28,0,side,0):new Thickness(box.Locked?28:8,0,box.Locked?28:8,0);
            }
            frame.MouseEnter+=(s,e)=>Tools(true);
            frame.MouseLeave+=(s,e)=>Tools(false);
            // A wheel over the header or padding must not turn the desktop page.
            frame.MouseWheel+=(s,e)=>e.Handled=true;
            frame.MouseRightButtonUp+=(s,e)=>{if(EditingTitle)return;e.Handled=true;BoxMenu(box);};
            frame.MouseLeftButtonDown+=(s,e)=>{if(EditingTitle)return;selection.Clear();PaintSelection();Focus();e.Handled=true;};
            frame.Drop+=(s,e)=>CommitDrop(e,box,null);
            inner.Children.Add(bar);

            Action<double,double> reflow=null;
            if(!box.Collapsed)
            {
                var content=new Canvas{Background=Brushes.Transparent};
                var scroller=new ScrollViewer{Margin=new Thickness(4,header,4,5),Content=content,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,CanContentScroll=false};
                content.MouseLeftButtonDown+=(s,e)=>BeginSelection(e,boxId,scroller);
                int across=1,usedSlots=0;
                double tw=1,inset=0,pitch=box.List?27:GridSpacing.Y,th=pitch;
                double imageSize=box.List?17:NativeIconSize*(box.Size==28?2.0/3:box.Size==46?4.0/3:1);
                double iconRowHeight=imageSize+44; // Both caption lines and all frame and label insets.
                var icons=new List<Tuple<int,Border>>();
                if(boxSlots!=null)
                    foreach(var slot in boxSlots)
                    {
                        if(!owner.Live.TryGetValue(slot.Key,out var item))continue;
                        // Keep gaps between icons, but never scroll to trailing reserved slots.
                        usedSlots=Math.Max(usedSlots,slot.Index+1);
                        var tile=Tile(item,box.List?80:GridSpacing.X-1,th-1,imageSize,box.List);
                        icons.Add(Tuple.Create(slot.Index,tile));content.Children.Add(tile);
                    }
                var hint=Ui.Text("拖入桌面图标",11.5,"#EFFFFFFF");
                if(usedSlots==0)
                {
                    hint.Effect=HintShadow;hint.TextAlignment=TextAlignment.Center;
                    hint.IsHitTestVisible=false;content.Children.Add(hint);
                }
                // Reposition the existing visuals on every size change. No disk I/O or icon reload in a drag.
                reflow=(width,height)=>{
                    double available=width-10,room=height-header-9;
                    across=box.List?1:Math.Max(1,(int)Math.Floor(available/GridSpacing.X+Box.Eps));
                    double previous=th;
                    th=pitch;
                    // Only the inside of an icon group may fit an extra row.
                    if(!box.List && owner.Data.Spacing.Vertical==0)
                    {
                        int rows=(int)Math.Floor(room/pitch+Box.Eps);
                        double fitted=room/(rows+1);
                        if(usedSlots>rows*across && fitted>=iconRowHeight)th=fitted;
                    }
                    if(content.Width!=available || previous!=th)
                    {
                        tw=box.List?available:Math.Min(available,GridSpacing.X);
                        inset=Math.Max(0,(available-across*tw)/2);
                        foreach(var icon in icons)
                        {
                            var tile=icon.Item2;tile.Width=tw-1;tile.Height=th-1;
                            Canvas.SetLeft(tile,inset+icon.Item1%across*tw);Canvas.SetTop(tile,icon.Item1/across*th);
                        }
                        content.Width=available;
                    }
                    // The last icon needs its caption, not the gap before another row.
                    double lastRowHeight=box.List?th:Math.Min(th,iconRowHeight);
                    double extent=usedSlots==0?0:((usedSlots-1)/across)*th+lastRowHeight;
                    content.Height=Math.Max(room,extent);
                    if(usedSlots==0){hint.Width=available;Canvas.SetTop(hint,Math.Max(0,content.Height/2-10));}
                };
                int Index(Point p)=>(int)(p.Y/th)*across+Math.Max(0,Math.Min(across-1,(int)((p.X-inset)/tw)));
                targets[box.Id]=pt=>{
                    var local=canvas.TranslatePoint(pt,content);
                    if(pt.Y-box.Y*CH<header+4 || local.Y<0 || local.X<0)return null;
                    return Index(local);
                };
                content.Drop+=(s,e)=>CommitDrop(e,box,Index(e.GetPosition(content)));
                inner.Children.Add(scroller);
                if(scroll.TryGetValue(box.Id,out var offset))scroller.ScrollToVerticalOffset(offset);
                scroller.PreviewMouseWheel+=(s,e)=>{
                    e.Handled=true;
                    if(rubber!=null || e.Delta==0 || scroller.ScrollableHeight<=2)return;
                    scroller.ScrollToVerticalOffset(scroller.VerticalOffset+(e.Delta>0?-th:th));};
                var marker=new Border{Width=3,CornerRadius=new CornerRadius(2),Background=Ui.B("#AFFFFFFF"),
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Collapsed,IsHitTestVisible=false};
                scroller.ScrollChanged+=(s,e)=>{
                    marker.Visibility=scroller.ScrollableHeight>2?Visibility.Visible:Visibility.Collapsed;
                    if(scroller.ScrollableHeight<=2){scroll.Remove(box.Id);return;}
                    scroll[box.Id]=scroller.VerticalOffset;
                    marker.Height=Math.Max(14,scroller.ViewportHeight*scroller.ViewportHeight/scroller.ExtentHeight);
                    marker.Margin=new Thickness(0,header+(scroller.ViewportHeight-marker.Height)*scroller.VerticalOffset/scroller.ScrollableHeight,2,0);
                };
                inner.Children.Add(marker);
            }

            void Display(Box b)
            {
                double width=b.W*CW-BoxDrag.Gap,height=b.Collapsed?header+2:b.H*CH-BoxDrag.Gap;
                if(frame.Width!=width || frame.Height!=height)
                {
                    frame.Width=width;frame.Height=height;reflow?.Invoke(width,height);Tools(frame.IsMouseOver);
                }
            }
            Put(canvas,frame,box.X*CW+BoxDrag.Gap/2,box.Y*CH+BoxDrag.Gap/2);
            frame.Display=Display;Display(box);
            AttachTransform(bar,frame,Edge.Move);
            if(box.Locked)return;

            void Grip(Edge side,HorizontalAlignment horizontal,VerticalAlignment vertical,Cursor cursor)
            {
                bool corner=horizontal!=HorizontalAlignment.Stretch && vertical!=VerticalAlignment.Stretch;
                var handle=new Border{Background=Brushes.Transparent,HorizontalAlignment=horizontal,VerticalAlignment=vertical,
                    Width=horizontal==HorizontalAlignment.Stretch?double.NaN:corner?10:4.5,
                    Height=vertical==VerticalAlignment.Stretch?double.NaN:corner?10:4.5,Cursor=cursor,Tag=side};
                inner.Children.Add(handle);
                AttachTransform(handle,frame,side);
            }
            const HorizontalAlignment L=HorizontalAlignment.Left,R=HorizontalAlignment.Right;
            const VerticalAlignment T=VerticalAlignment.Top,B=VerticalAlignment.Bottom;
            Grip(Edge.Left,L,VerticalAlignment.Stretch,Cursors.SizeWE);
            Grip(Edge.Right,R,VerticalAlignment.Stretch,Cursors.SizeWE);
            if(box.Collapsed)return;
            Grip(Edge.Top,HorizontalAlignment.Stretch,T,Cursors.SizeNS);
            Grip(Edge.Bottom,HorizontalAlignment.Stretch,B,Cursors.SizeNS);
            Grip(Edge.Left|Edge.Top,L,T,Cursors.SizeNWSE);
            Grip(Edge.Right|Edge.Top,R,T,Cursors.SizeNESW);
            Grip(Edge.Left|Edge.Bottom,L,B,Cursors.SizeNESW);
            Grip(Edge.Right|Edge.Bottom,R,B,Cursors.SizeNWSE);
        }

        Action cancelTransform;
        void AttachTransform(FrameworkElement handle,BoxFrame frame,Edge edge)
        {
            Point start=new Point();var box=frame.Original;
            var guides=new Dictionary<(bool vertical,double value),Border>();
            void ClearGuides()
            {
                foreach(var guide in guides.Values)canvas.Children.Remove(guide);
                guides.Clear();
            }
            void ShowGuides(Box b)
            {
                // Aligned edges tend to persist across frames. Only add and remove actual changes.
                if(guides.Count>0)
                    foreach(var key in guides.Keys.ToArray())
                    {
                        double v=key.value;
                        if(key.vertical?(v==b.X || v==b.Right):(v==b.Y || v==b.Bottom))continue;
                        canvas.Children.Remove(guides[key]);guides.Remove(key);
                    }
                void Line(bool vertical,double value)
                {
                    if(guides.ContainsKey((vertical,value)))return;
                    var line=new Border{Width=vertical?1:canvas.Width,Height=vertical?canvas.Height:1,
                        Background=GuideBrush,IsHitTestVisible=false};
                    Panel.SetZIndex(line,101);guides.Add((vertical,value),line);
                    Put(canvas,line,vertical?value*CW:0,vertical?0:value*CH);
                }
                bool Same(double v,double a,double c)=>Math.Abs(v-a)<Box.Eps || Math.Abs(v-c)<Box.Eps;
                foreach(var o in Model.Boxes)
                {
                    if(o==box)continue;
                    if(Same(b.X,o.X,o.Right))Line(true,b.X);
                    if(Same(b.Right,o.X,o.Right))Line(true,b.Right);
                    if(Same(b.Y,o.Y,o.Bottom))Line(false,b.Y);
                    if(Same(b.Bottom,o.Y,o.Bottom))Line(false,b.Bottom);
                }
            }
            Vector latest=default;
            bool queued=false;
            void Flush(object sender,EventArgs args)
            {
                if(queued){CompositionTarget.Rendering-=Flush;queued=false;}
                if(!handle.IsMouseCaptured)return;
                bool snap=(Keyboard.Modifiers&ModifierKeys.Shift)==0;
                var next=frame.Preview(edge,latest,snap);
                if(snap)ShowGuides(next);else ClearGuides();
            }
            void Reset()
            {
                if(queued){CompositionTarget.Rendering-=Flush;queued=false;}
                ClearGuides();cancelTransform=null;frame.Cancel();
            }
            if(edge==Edge.Move)handle.Cursor=box.Locked?Cursors.Arrow:Cursors.SizeAll;
            handle.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;
                if(edge==Edge.Move && e.ClickCount==2){BeginRename(box);return;}
                if(box.Locked)return;
                Focus();start=e.GetPosition(canvas);
                if(handle.CaptureMouse())cancelTransform=()=>handle.ReleaseMouseCapture();
            };
            handle.MouseMove+=(s,e)=>{
                if(!handle.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed)return;
                latest=e.GetPosition(canvas)-start;
                if(queued || (latest.LengthSquared<2.25 && frame.Pending==null))return;
                queued=true;CompositionTarget.Rendering+=Flush;
            };
            handle.LostMouseCapture+=(s,e)=>{if(e.OriginalSource==handle)Reset();};
            handle.MouseLeftButtonUp+=(s,e)=>{
                if(!handle.IsMouseCaptured)return;
                if(!AreaStable()){CancelGeometryInteraction();e.Handled=true;return;}
                latest=e.GetPosition(canvas)-start;
                if(queued || frame.Pending!=null || latest.LengthSquared>=2.25)Flush(null,EventArgs.Empty);
                var n=frame.Pending;handle.ReleaseMouseCapture();e.Handled=true;
                frame.Commit(edge,n);
            };
        }

        void BoxMenu(Box box)
        {
            string boxId=box.Id;
            var colors=Ui.Item("背景颜色");var alpha=Ui.Item("背景不透明度");var sizes=Ui.Item("图标大小");
            for(int i=0;i<Tints.Length;i++)
            {
                int value=i;colors.Items.Add(Ui.Item(TintNames[i],()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Tint=value;}),box.Tint==value));
            }
            foreach(int value in new[]{0,5,10,12,15,20,30,40,55,70,85})
                alpha.Items.Add(Ui.Item(value+"%",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Opacity=value;}),box.Opacity==value));
            foreach(int value in new[]{28,36,46})
                sizes.Items.Add(Ui.Item(value==28?"小图标":value==36?"中等图标":"大图标",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null){b.List=false;b.Size=value;}}),!box.List && box.Size==value));
            var source=Model.Slots.Where(s=>s.BoxId==boxId && owner.Live.ContainsKey(s.Key))
                .OrderBy(s=>owner.Live[s.Key].Label,StringComparer.CurrentCultureIgnoreCase).Select(s=>s.Key).ToList();
            Ui.Popup(Ui.Item("重命名",()=>BeginRename(box),false,"\uE8AC"),
                Ui.Item(box.Locked?"解锁位置":"锁定位置",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Locked=!b.Locked;}),false,box.Locked?"\uE785":"\uE72E"),
                Ui.Item(box.Collapsed?"展开":"折叠",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.Collapsed=!b.Collapsed;})),null,
                Ui.Item(box.List?"切换为图标":"切换为列表",()=>owner.Change(m=>{var b=m.Group(boxId);if(b!=null)b.List=!b.List;})),sizes,colors,alpha,
                Ui.Item("按名称排序",()=>owner.Change(m=>m.Place(source,boxId))),null,
                Ui.Item("新建格子",()=>owner.Create(source:this),false,"\uE710"),Ui.Item("解散格子",()=>owner.Dissolve(box)));
        }
    }
}
