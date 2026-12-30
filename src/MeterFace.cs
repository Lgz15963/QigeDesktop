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
        static readonly Brush Dim=Ui.B("#4DFFFFFF"),LightTrack=Ui.B("#33051830"),
            Memory=Ui.B("#61ECD3"),CPU=Ui.B("#72BFFF"),LightMemory=Ui.B("#007662"),LightCpu=Ui.B("#0756C9");
        MonitorSettings options=new MonitorSettings();
        MeterReading reading;
        bool dark=true;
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
            if(a==Metric.Upload || a==Metric.Download || b==Metric.Upload || b==Metric.Download)return 88;
            return 61;
        }
        internal static double DesiredWidth(MonitorSettings settings)
            =>Column(settings,0)+Column(settings,1)+8;
        internal void Update(MonitorSettings config,MeterReading values,bool isDark)
        {
            options=config;reading=values;dark=isDark;InvalidateVisual();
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
            Brush ink=dark?Brushes.White:Ui.B("#101E31");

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
                Brush accent=dark?(cpu?CPU:Memory):(cpu?LightCpu:LightMemory);
                var pen=new Pen(accent,1.65){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                dc.DrawEllipse(null,new Pen(dark?Dim:LightTrack,1.65),center,radius,radius);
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
                        var pen=new Pen(ink,1.15){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                        var tip=new Point(x,y+sign*5);
                        dc.DrawLine(pen,tip,new Point(x,y-sign*5));
                        dc.DrawLine(pen,tip,new Point(x-2.8,y+sign*2.3));
                        dc.DrawLine(pen,tip,new Point(x+2.8,y+sign*2.3));
                        Label(MeterReading.Rate(up?reading.Upload:reading.Download),start+13,y,12,width-14,false,true);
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
