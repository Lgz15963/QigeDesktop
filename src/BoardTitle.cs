using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Qige
{
    internal sealed partial class Board
    {
        Border titleEditor;
        Action<bool> finishTitle;
        internal bool EditingTitle=>titleEditor!=null;
        internal void EndTitleEdit(bool save)=>finishTitle?.Invoke(save);

        BoxFrame FindFrame(Box box)=>canvas.Children.OfType<BoxFrame>().FirstOrDefault(f=>f.Original==box);
        internal void RefreshTitle(Box box)=>FindFrame(box)?.RefreshTitle();

        internal void BeginRename(Box box,bool justCreated=false)
        {
            EndTitleEdit(true);
            var frame=FindFrame(box);
            if(frame==null)return;
            cancelTransform?.Invoke();
            ClearRubber();EndDrag();
            var header=frame.Header;
            var inner=(Grid)frame.Child;
            var field=new TextBox{
                Text=box.Title,MaxLength=64,FontFamily=Ui.Font,FontSize=11.6,TextAlignment=TextAlignment.Center,
                VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(4,0,4,0),
                Background=Brushes.Transparent,Foreground=Brushes.White,CaretBrush=Brushes.White,
                SelectionBrush=Ui.B("#3286FC"),SelectionOpacity=.38,BorderThickness=new Thickness(0),
                Cursor=Cursors.IBeam,FocusVisualStyle=null,AllowDrop=false
            };
            System.Windows.Automation.AutomationProperties.SetName(field,"格子名称");
            // A desktop HwndSource has no Window template providing the caret's adorner layer.
            var editor=new Border{
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(9,5,9,0),
                Height=header.Height-10,MaxWidth=220,CornerRadius=new CornerRadius(4),
                Background=Ui.B("#E52A384C"),BorderBrush=Ui.B("#D0D4E7FF"),BorderThickness=new Thickness(1),
                Child=new AdornerDecorator{Child=field}
            };
            titleEditor=editor;
            header.Visibility=Visibility.Hidden;
            Panel.SetZIndex(editor,2);
            inner.Children.Add(editor);
            finishTitle=save=>{
                finishTitle=null;titleEditor=null;
                header.Visibility=Visibility.Visible;
                inner.Children.Remove(editor);
                if(save)owner.Rename(box,field.Text,justCreated);
            };
            field.PreviewKeyDown+=(s,e)=>{
                // IME-processed Enter and Escape belong to the candidate window.
                if(e.Key!=Key.Enter && e.Key!=Key.Escape && e.Key!=Key.Tab)return;
                e.Handled=true;
                EndTitleEdit(e.Key!=Key.Escape);
                Focus();
            };
            field.LostKeyboardFocus+=(s,e)=>{
                if(titleEditor!=editor || e.NewFocus is MenuItem || e.NewFocus is ContextMenu)return;
                EndTitleEdit(true);
            };
            // Wait for the originating context menu to release focus before selecting the name.
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(titleEditor!=editor)return;
                field.Focus();field.SelectAll();
            }));
        }
    }
}
