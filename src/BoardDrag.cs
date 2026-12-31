using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Qige
{
    internal sealed partial class Board
    {
        // The pointer image and the drop outline are independent. Moving inside a target
        // only translates the image, without changing layout or repainting the box interior.
        internal sealed class ItemDrag
        {
            readonly Board board;
            readonly Vector grab;
            readonly TranslateTransform pointer=new TranslateTransform(),position=new TranslateTransform(),label=new TranslateTransform();
            internal readonly Border Outline=new Border{
                BorderThickness=new Thickness(1.7),BorderBrush=Ui.B("#85EDFF"),
                CornerRadius=new CornerRadius(4),IsHitTestVisible=false
            };
            internal readonly Image Icon;
            readonly TextBlock caption=Ui.Text("",12);
            readonly Border hint;
            Entry lastFolder;
            ModifierKeys lastKeys;
            Rect target=Rect.Empty;

            internal ItemDrag(Board board,ImageSource image,double size,Vector grab)
            {
                this.board=board;this.grab=grab;
                Outline.RenderTransform=position;
                Icon=TileImage(image,size);
                caption.MaxWidth=200;
                hint=new Border{Child=caption,RenderTransform=label,Background=Ui.B("#F5FFFFFF"),CornerRadius=new CornerRadius(5),
                    Padding=new Thickness(8,4,8,4),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
                Panel.SetZIndex(hint,104);
                board.canvas.Children.Add(hint);
                Icon.Opacity=.82;Icon.IsHitTestVisible=false;Icon.RenderTransform=pointer;
                Panel.SetZIndex(Outline,102);Panel.SetZIndex(Icon,103);
                board.canvas.Children.Add(Outline);board.canvas.Children.Add(Icon);
            }

            internal void Move(Point p)
            {
                pointer.X=Math.Max(0,Math.Min(p.X+grab.X,board.canvas.Width-Icon.Width));
                pointer.Y=Math.Max(0,Math.Min(p.Y+grab.Y,board.canvas.Height-Icon.Height));
                var folder=board.FileTarget(p);
                if(folder!=null && board.selection.Contains(folder.Key))folder=null;
                var keys=Keyboard.Modifiers;
                if(folder!=lastFolder || lastKeys!=keys)
                {
                    lastFolder=folder;lastKeys=keys;
                    hint.Visibility=folder==null?Visibility.Collapsed:Visibility.Visible;
                    if(folder!=null)
                    {
                        bool shift=(keys&ModifierKeys.Shift)!=0,ctrl=(keys&ModifierKeys.Control)!=0;
                        bool link=(keys&ModifierKeys.Alt)!=0 || (ctrl && shift);
                        if(WindowsFiles.IsRecycleBin(folder))caption.Text=shift?"永久删除":"移入回收站";
                        else
                        {
                            bool crossDrive=board.pressed!=null && board.owner.Live.TryGetValue(board.pressed,out var source) &&
                                !Layout.Keys.Equals(System.IO.Path.GetPathRoot(source.Path),System.IO.Path.GetPathRoot(WindowsFiles.FolderPath(folder)));
                            caption.Text=(link?"创建快捷方式到 ":ctrl || (!shift && crossDrive)?"复制到 ":"移动到 ")+folder.Label;
                        }
                        hint.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    }
                }
                if(folder!=null)
                {
                    label.X=Math.Max(0,Math.Min(p.X+15,board.canvas.Width-hint.DesiredSize.Width));
                    label.Y=Math.Max(0,Math.Min(p.Y+20,board.canvas.Height-hint.DesiredSize.Height));
                }
                var box=board.BoxAt(p);
                Rect rect=Rect.Empty;
                if(folder==null && box==null && !board.LooseTarget(p,board.selection,out rect,out _).HasValue)
                {
                    if(Outline.Visibility!=Visibility.Collapsed)Outline.Visibility=Visibility.Collapsed;
                    target=Rect.Empty;
                    return;
                }
                if(Outline.Visibility!=Visibility.Visible)Outline.Visibility=Visibility.Visible;
                var cw=board.CW;
                if(folder!=null)rect=board.TargetBounds(folder);
                else if(box==null)rect.Inflate(-3,-3);
                else rect=new Rect(box.X*cw+BoxDrag.Gap/2,box.Y*board.CH+BoxDrag.Gap/2,box.W*cw-BoxDrag.Gap,
                             box.Collapsed?HeaderHeight+2:box.H*board.CH-BoxDrag.Gap);
                if(rect==target)return;
                target=rect;
                position.X=rect.X;position.Y=rect.Y;
                if(Outline.Width!=rect.Width)Outline.Width=rect.Width;
                if(Outline.Height!=rect.Height)Outline.Height=rect.Height;
            }

            internal void Remove()
            {
                board.canvas.Children.Remove(hint);
                board.canvas.Children.Remove(Icon);board.canvas.Children.Remove(Outline);
            }
        }
    }
}
