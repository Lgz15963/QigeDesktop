using System;
using System.Windows;
using System.Windows.Controls;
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
            readonly TranslateTransform pointer=new TranslateTransform(),position=new TranslateTransform();
            internal readonly Border Outline=new Border{
                BorderThickness=new Thickness(1.7),BorderBrush=Ui.B("#85EDFF"),
                CornerRadius=new CornerRadius(4),IsHitTestVisible=false
            };
            internal readonly Image Icon;
            Rect target=Rect.Empty;

            internal ItemDrag(Board board,ImageSource image,double size,Vector grab)
            {
                this.board=board;this.grab=grab;
                Outline.RenderTransform=position;
                Icon=new Image{Source=image,Width=size,Height=size,Opacity=.82,
                    IsHitTestVisible=false,RenderTransform=pointer};
                Panel.SetZIndex(Outline,102);Panel.SetZIndex(Icon,103);
                board.canvas.Children.Add(Outline);board.canvas.Children.Add(Icon);
            }

            internal void Move(Point p)
            {
                pointer.X=p.X+grab.X;pointer.Y=p.Y+grab.Y;
                var box=board.BoxAt(p);
                if(box==null && (p.X<0 || p.Y<0 || p.X>=board.canvas.Width || p.Y>=board.Model.Rows*CH))
                {
                    if(Outline.Visibility!=Visibility.Collapsed)Outline.Visibility=Visibility.Collapsed;
                    target=Rect.Empty;
                    return;
                }
                if(Outline.Visibility!=Visibility.Visible)Outline.Visibility=Visibility.Visible;
                var cw=board.CW;
                var rect=box==null?
                    new Rect(Math.Floor(p.X/cw)*cw+3,Math.Floor(p.Y/CH)*CH+3,cw-6,CH-6):
                    new Rect(box.X*cw+BoxDrag.Gap/2,box.Y*CH+BoxDrag.Gap/2,box.W*cw-BoxDrag.Gap,
                             box.Collapsed?HeaderHeight+2:box.H*CH-BoxDrag.Gap);
                if(rect==target)return;
                target=rect;
                position.X=rect.X;position.Y=rect.Y;
                if(Outline.Width!=rect.Width)Outline.Width=rect.Width;
                if(Outline.Height!=rect.Height)Outline.Height=rect.Height;
            }

            internal void Remove()
            {
                board.canvas.Children.Remove(Icon);board.canvas.Children.Remove(Outline);
            }
        }
    }
}