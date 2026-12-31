using System;
using System.Collections.Generic;
using System.Linq;

namespace Qige
{
    [Flags]
    internal enum Edge { Move=0, Left=1, Right=2, Top=4, Bottom=8 }

    // Deltas refer to the original mouse-down position. Never accumulate rounding or write
    // temporary positions to the model while a frame is being dragged.
    internal static class BoxDrag
    {
        internal const double CellHeight=94,MinWidth=132,MinHeight=82,Gap=5;
        const double Magnet=4;
        static double Clamp(double n,double min,double max)=>Math.Max(min,Math.Min(max,n));

        static void Axis(ref double begin,ref double end,double delta,bool leading,bool trailing,
            double minimum,double maximum,List<Box> boxes,string ignoreId,bool vertical,double distance)
        {
            if(delta==0 || (!leading&&!trailing))return;
            double shift=delta;
            double lo=leading?-begin:minimum-(end-begin);
            double hi=trailing?maximum-end:end-begin-minimum;
            double nearest=distance;
            if(distance>0)
            {
                double b0=begin,e0=end;
                void Consider(double candidate)
                {
                    double d=Math.Abs(candidate-delta);
                    if(d>=nearest || candidate<lo || candidate>hi)return;
                    nearest=d;shift=candidate;
                }
                void CheckGuide(double guide)
                {
                    if(leading)Consider(guide-b0);
                    if(trailing)Consider(guide-e0);
                }
                CheckGuide(0.0);
                CheckGuide(maximum);
                for(int i=0;i<boxes.Count;i++)
                {
                    var b=boxes[i];
                    if(b.Id==ignoreId)continue;
                    CheckGuide(vertical?b.Y:b.X);
                    CheckGuide(vertical?b.Bottom:b.Right);
                }
            }
            shift=Clamp(shift,lo,hi);
            if(leading)begin+=shift;
            if(trailing)end+=shift;
        }

        internal static Box Preview(Layout layout,Box start,Edge handle,double dx,double dy,bool snap,IconGrid grid=null)
        {
            var box=start.Copy();
            if(start.Locked)return box;
            var boxes=layout.Boxes;
            double l=start.X,r=start.Right,t=start.Y,bottom=start.Bottom;
            bool move=handle==Edge.Move;
            bool left=(handle&Edge.Left)!=0,right=(handle&Edge.Right)!=0;
            bool top=(handle&Edge.Top)!=0,down=(handle&Edge.Bottom)!=0;
            double cw=grid?.CellWidth??layout.CellWidth,ch=grid?.CellHeight??CellHeight;
            Axis(ref l,ref r,dx/cw,move||left,move||right,MinWidth/layout.CellWidth,layout.Columns,boxes,start.Id,false,snap?Magnet/cw:0);
            Axis(ref t,ref bottom,dy/ch,move||top,move||down,MinHeight/CellHeight,layout.Rows,boxes,start.Id,true,snap?Magnet/ch:0);

            if(!move)
            {
                // Stop the moving edge at a neighbor, leaving the opposite edge anchored.
                for(int i=0;i<boxes.Count;i++)
                {
                    var other=boxes[i];
                    if(other.Id==start.Id)continue;
                    if(l>=other.Right-Box.Eps || r<=other.X+Box.Eps || t>=other.Bottom-Box.Eps || bottom<=other.Y+Box.Eps)continue;
                    if(left && start.X>=other.Right-Box.Eps)l=other.Right;
                    else if(right && start.Right<=other.X+Box.Eps)r=other.X;
                    else if(top && start.Y>=other.Bottom-Box.Eps)t=other.Bottom;
                    else if(down && start.Bottom<=other.Y+Box.Eps)bottom=other.Y;
                }
            }
            box.X=l;box.Y=t;
            if(!move){box.W=r-l;box.H=bottom-t;}
            return box;
        }

        // Allow dragging across a neighbor. On release prefer the nearest clear edge
        // instead of losing the whole movement or allowing one group to cover another.
        internal static Box Finish(Layout layout,Box original,Box candidate,Edge handle,IconGrid grid=null)
        {
            if(original.Locked)return original;
            if(layout.Fits(candidate))return candidate;
            if(handle!=Edge.Move)return original;
            var xs=new HashSet<double>{0,layout.Columns-original.W,original.X,candidate.X};
            var ys=new HashSet<double>{0,layout.Rows-original.H,original.Y,candidate.Y};
            foreach(var b in layout.Boxes.Where(b=>b.Id!=original.Id))
            {
                xs.Add(b.X-original.W);xs.Add(b.Right);
                ys.Add(b.Y-original.H);ys.Add(b.Bottom);
            }
            var result=original.Copy();
            double best=double.PositiveInfinity;
            foreach(double x in xs)foreach(double y in ys)
            {
                double dx=(x-candidate.X)*(grid?.CellWidth??layout.CellWidth),dy=(y-candidate.Y)*(grid?.CellHeight??CellHeight);
                double d=dx*dx+dy*dy;
                if(d>=best)continue;
                var probe=original.Copy();probe.X=x;probe.Y=y;
                if(!layout.Fits(probe))continue;
                result=probe;best=d;
            }
            return result;
        }
    }
}
