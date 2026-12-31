using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Qige
{
    // A single drawing surface is used in the actual taskbar and in the settings preview.
    internal sealed class MeterFace:FrameworkElement
    {
        static readonly Typeface UiFont=new Typeface("Microsoft YaHei UI");
        static readonly Typeface Numbers=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
        static readonly Brush Dim=Ui.B("#4DFFFFFF"),LightTrack=Ui.B("#33051830"),LightInk=Ui.B("#101E31"),
            Memory=Ui.B("#61ECD3"),CPU=Ui.B("#72BFFF"),LightMemory=Ui.B("#007662"),LightCpu=Ui.B("#0756C9");
        static Pen FreezePen(Brush brush,double thickness,bool round=false)
        {
            var pen=new Pen(brush,thickness);
            if(round){pen.StartLineCap=PenLineCap.Round;pen.EndLineCap=PenLineCap.Round;}
            pen.Freeze();return pen;
        }
        static readonly Pen TrackDark=FreezePen(Dim,1.65),TrackLight=FreezePen(LightTrack,1.65),
            CpuDark=FreezePen(CPU,1.65,true),CpuLight=FreezePen(LightCpu,1.65,true),
            MemDark=FreezePen(Memory,1.65,true),MemLight=FreezePen(LightMemory,1.65,true),
            ArrowDark=FreezePen(Brushes.White,1.15,true),ArrowLight=FreezePen(LightInk,1.15,true);
        MonitorSettings options=new MonitorSettings();
        MeterReading reading;
        Metric c0,c1,c2,c3;
        int shownCpu=int.MinValue,shownMem=int.MinValue;
        string shownUp,shownDown;
        bool dark=true,initialized;
        internal MeterFace()
        {
            SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            ClipToBounds=true;
        }
        static double Column(MonitorSettings settings,int col)
        {
            var a=settings.Cells[col];var b=settings.Cells[col+2];
            if(a==Metric.Empty && b==Metric.Empty)return 0;
            if(a==Metric.Upload || a==Metric.Download || b==Metric.Upload || b==Metric.Download)return 78;
            return 61;
        }
        internal static double DesiredWidth(MonitorSettings settings)
            =>Column(settings,0)+Column(settings,1)+8;
        internal bool Update(MonitorSettings config,MeterReading values,bool isDark)
        {
            var cells=config.Cells;
            bool hasUp=false,hasDown=false,hasCpu=false,hasMem=false;
            for(int i=0;i<4;i++)
            {
                switch(cells[i])
                {
                    case Metric.Upload:hasUp=true;break;
                    case Metric.Download:hasDown=true;break;
                    case Metric.Cpu:hasCpu=true;break;
                    case Metric.Memory:hasMem=true;break;
                }
            }
            string upText=hasUp?MeterReading.Rate(values.Upload):null;
            string downText=hasDown?MeterReading.Rate(values.Download):null;
            int cpuVal=hasCpu?values.Cpu:int.MinValue;
            int memVal=hasMem?values.Memory:int.MinValue;
            if(initialized && dark==isDark && c0==cells[0] && c1==cells[1] && c2==cells[2] && c3==cells[3] &&
                shownCpu==cpuVal && shownMem==memVal && shownUp==upText && shownDown==downText)
                return false;
            initialized=true;
            c0=cells[0];c1=cells[1];c2=cells[2];c3=cells[3];
            shownCpu=cpuVal;shownMem=memVal;shownUp=upText;shownDown=downText;
            options=config;reading=values;dark=isDark;
            InvalidateVisual();
            return true;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if(w<=0 || h<=0)return;
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
            double available=DesiredWidth(options);
            double factor=Math.Min(w/available,Math.Min(1.06,h/42));
            if(factor<=0)return;
            double row=Math.Min(24,h/(factor*2));
            double ppd=VisualTreeHelper.GetDpi(this).PixelsPerDip*factor;
            dc.PushTransform(new TranslateTransform((w-available*factor)/2,(h-row*2*factor)/2));
            dc.PushTransform(new ScaleTransform(factor,factor));
            Brush ink=dark?Brushes.White:LightInk;
            Pen trackPen=dark?TrackDark:TrackLight;
            Pen arrowPen=dark?ArrowDark:ArrowLight;

            void Label(string value,double x,double y,double font,double max,bool center=false,bool digits=false)
            {
                var text=new FormattedText(value,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                    digits?Numbers:UiFont,font,ink,ppd);
                if(text.Width>max)text.SetFontSize(Math.Max(6,font*max/text.Width));
                dc.DrawText(text,new Point(x-(center?text.Width/2:0),y-text.Height/2));
            }
            void Arc(double x,double y,int value,bool cpu)
            {
                var center=new Point(x,y);
                double radius=Math.Min(10.1,row/2-1.35);
                Pen pen=dark?(cpu?CpuDark:MemDark):(cpu?CpuLight:MemLight);
                dc.DrawEllipse(null,trackPen,center,radius,radius);
                if(value>=100)dc.DrawEllipse(null,pen,center,radius,radius);
                else if(value>0)
                {
                    double angle=2*Math.PI*value/100;
                    var to=new Point(x+radius*Math.Sin(angle),y-radius*Math.Cos(angle));
                    var path=new StreamGeometry();
                    using(var geo=path.Open())
                    {
                        geo.BeginFigure(new Point(x,y-radius),false,false);
                        geo.ArcTo(to,new Size(radius,radius),0,value>50,SweepDirection.Clockwise,true,false);
                    }
                    path.Freeze();dc.DrawGeometry(null,pen,path);
                }
                Label(value<0?"–":value+"%",x,y,9.1,2*radius-3.1,true,true);
            }
            double start=4;
            for(int col=0;col<2;++col)
            {
                double width=Column(options,col);
                if(width==0)continue;
                for(int r=0;r<2;r++)
                {
                    var metric=options.Cells[r*2+col];
                    double y=(r+.5)*row;
                    if(metric==Metric.Empty)continue;
                    if(metric==Metric.Upload || metric==Metric.Download)
                    {
                        bool up=metric==Metric.Upload;
                        double x=start+5,sign=up?-1:1;
                        var tip=new Point(x,y+sign*5);
                        dc.DrawLine(arrowPen,tip,new Point(x,y-sign*5));
                        dc.DrawLine(arrowPen,tip,new Point(x-2.8,y+sign*2.3));
                        dc.DrawLine(arrowPen,tip,new Point(x+2.8,y+sign*2.3));
                        Label(up?(shownUp??MeterReading.Rate(reading.Upload)):(shownDown??MeterReading.Rate(reading.Download)),start+13,y,12,width-19,false,true);
                    }
                    else
                    {
                        bool cpu=metric==Metric.Cpu;
                        double x=start+(width-60)/2;
                        Label(cpu?"CPU":"内存",x+1,y,11.3,30);
                        Arc(x+46,y,cpu?reading.Cpu:reading.Memory,cpu);
                    }
                }
                start+=width;
            }
            dc.Pop();dc.Pop();
        }
    }
}
