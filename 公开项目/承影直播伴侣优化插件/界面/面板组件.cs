using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        TextBlock windowText;
        Button fold;
        static Brush B(string hex)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        TextBlock Label(string text,double size=15,bool bold=false, Brush color=null)
        {
            return new TextBlock{Text=text??"",FontSize=size,TextWrapping=TextWrapping.Wrap,
                VerticalAlignment=VerticalAlignment.Center, Foreground=color??ink,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
        }
        static readonly ControlTemplate ButtonStyle=(ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
                <Border Name='wrap' CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                 BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
                  <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='wrap' Property='Opacity' Value='0.75'/></Trigger>
                  <Trigger Property='IsPressed' Value='True'><Setter TargetName='wrap' Property='Opacity' Value='0.52'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='wrap' Property='Opacity' Value='0.44'/></Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>");
        static readonly ControlTemplate ToggleStyle=(ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='CheckBox'>
              <Grid Background='Transparent' Height='46' Width='58'>
                <Border Name='track' Background='#A7A8A9' Width='46' Height='26' CornerRadius='13' Padding='4'>
                  <Ellipse Name='thumb' Width='18' Height='18' Fill='White' HorizontalAlignment='Left'/>
                </Border>
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property='IsChecked' Value='True'>
                  <Setter TargetName='track' Property='Background' Value='#141619'/>
                  <Setter TargetName='thumb' Property='HorizontalAlignment' Value='Right'/>
                </Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter TargetName='track' Property='Opacity' Value='0.36'/></Trigger>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='track' Property='Opacity' Value='0.80'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>");
        Button Btn(string name,Action action,bool primary=false)
        {
            var b=new Button{Content=name,MinHeight=42,Padding=new Thickness(16,7,16,7),FontSize=14,
                Background=primary?ink:Brushes.White,Foreground=primary?Brushes.White:ink,
                BorderBrush=primary?ink:rule,BorderThickness=new Thickness(1),Template=ButtonStyle,
                Cursor=System.Windows.Input.Cursors.Hand};
            b.Click+=(s,e)=>Safe(action);
            return b;
        }
        CheckBox Switch(string label,bool initial,Action<bool> set)
        {
            var box=new CheckBox{IsChecked=initial, Template=ToggleStyle, Cursor=System.Windows.Input.Cursors.Hand};
            System.Windows.Automation.AutomationProperties.SetName(box,label);
            box.Click+=(s,e)=>Safe(()=>set(box.IsChecked==true));
            return box;
        }
        static readonly string[] Paths={
            "M3,13 L5,7 Q6,4 10,6 H14 Q18,4 19,7 L21,14 Q23,21 18,18 L15,15 H9 L6,18 Q1,21 3,13 M6,10 H10 M8,8 V12 M15,11 h.4 M17,9 h.4",
            "M3,5 H21 V19 H3 Z M3,9 H21 M12,11 V16 M9,13 L12,16 15,13",
            "M3,5 H21 V19 H3 Z M3,9 H21 M12,12 V17 M9,15 L12,12 15,15",
            "M3,5 H21 M3,11 H16 M3,17 H11 M19,12 V21 M15,17 L19,21 23,17",
            "M3,3 H21 V17 H3 Z M12,17 V21 M8,21 H16",
            "M3,5 H21 V19 H3 Z M8,5 V19 M3,10 H8",
            "M3,12 H7 L10,4 L14,20 L17,12 H21"
        };
        void Row(string title,string desc,FrameworkElement control=null,int icon=-1,bool filled=false)
        {
            var row=new DockPanel();
            if (icon>=0)
            {
                var art=new System.Windows.Shapes.Path{Data=Geometry.Parse(Paths[icon]),Stroke=B("#41474D"),
                    StrokeThickness=1.6,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                    Stretch=Stretch.Uniform,Width=22,Height=24,Margin=new Thickness(1,0,17,0),
                    VerticalAlignment=VerticalAlignment.Center};
                DockPanel.SetDock(art,Dock.Left); row.Children.Add(art);
            }
            if(control!=null)
            {
                control.Margin=new Thickness(9,0,0,0);
                control.VerticalAlignment=VerticalAlignment.Center;
                DockPanel.SetDock(control,Dock.Right);row.Children.Add(control);
            }
            var line=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            line.Children.Add(Label(title,16,true));
            if(!String.IsNullOrEmpty(desc))
            {
                var d=Label(desc,14,false,muted);
                d.Margin=new Thickness(0,6,0,0);line.Children.Add(d);
            }
            row.Children.Add(line);
            body.Children.Add(new Border{Child=row,Background=filled?B("#ECEAE5"):Brushes.Transparent,
                Padding=filled?new Thickness(19,17,16,17):new Thickness(4,current==0?18:14,0,current==0?18:14),
                BorderBrush=rule,BorderThickness=new Thickness(0,0,0,filled?0:1),
                CornerRadius=new CornerRadius(filled?12:0),Margin=filled?new Thickness(0,8,0,9):new Thickness()});
        }
        void Heading(string title,string desc)
        {
            var h=Label(title,30,true);h.Margin=new Thickness(0,current==0?33:24,0,7);body.Children.Add(h);
            var d=Label(desc,15,false,muted);d.LineHeight=24;d.Margin=new Thickness(0,0,0,current==0?23:15);body.Children.Add(d);
        }
        void Help(string text)
        {
            var h=Label(text,14,false,muted);h.LineHeight=23;h.Margin=new Thickness(0,14,0,7);body.Children.Add(h);
        }
        void Actions(params Button[] buttons)
        {
            var bar=new WrapPanel{Margin=new Thickness(0,12,0,5)};
            foreach(var b in buttons) { b.Margin=new Thickness(0,5,10,3);bar.Children.Add(b); }
            body.Children.Add(bar);
        }
        void Info(string text) {feedback.Text=text;feedback.ToolTip=text;}
        void Safe(Action action)
        {
            try {action();}
            catch(Exception ex){Info(ex.Message);if(!testing)MessageBox.Show(this,ex.Message,NameText,MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
        string Pick(string title,string filter)
        {
            var dialog=new OpenFileDialog{Title=title,Filter=filter,CheckFileExists=true,Multiselect=false};
            return dialog.ShowDialog(this)==true?dialog.FileName:null;
        }
        static string Folder(string title)
        {
            using(var d=new Forms.FolderBrowserDialog{Description=title,ShowNewFolderButton=true})
                return d.ShowDialog()==Forms.DialogResult.OK ? d.SelectedPath:null;
        }
    }
}
