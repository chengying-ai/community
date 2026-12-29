#if WITH_UI
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        // 仅编入离线验证工具，演示不从桌面读取真实运行数据。
        internal void Example()
        {
            game="演示游戏.exe"; automatic=true; lower=true; active=true;
            Navigate(0);
            windowText.Text="演示中的伴侣窗口已展开";
            Info("界面示例，资源数值来自模拟数据。");
            panel.Update(true,TimeSpan.FromSeconds(31),"13.6.2",true,6.4,13.5,10.2,1435);
        }
    }
}
namespace Chengying.Tests
{
    static class DesktopTests
    {
        internal static void Run(string directory)
        {
            var desk=new ControlDesk(true);
            try
            {
                var host=(Grid)desk.Content;
                string[] titles={"运行优化","伴侣设置","场景检查","素材工坊","备份还原","连接设置","推流诊断"};
                for(int i=0;i<titles.Length;i++)
                {
                    desk.Navigate(i);
                    Show(host,1280,760,Path.Combine(directory,titles[i]+".png"));
                    if(i==0)
                    {
                        var container=(DockPanel)host.Children[1];
                        var panel=(StackPanel)container.Children.OfType<ScrollViewer>().Single().Content;
                        var toggle=panel.Children.OfType<Border>().Select(b=>b.Child as DockPanel).Where(p=>p!=null)
                            .SelectMany(p=>p.Children.OfType<CheckBox>()).Last();
                        toggle.IsChecked=false;
                        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                        if(!panel.Children.OfType<Border>().Select(b=>b.Child as DockPanel).Where(p=>p!=null)
                            .SelectMany(p=>p.Children.OfType<CheckBox>()).Any(c=>c.IsChecked==false))throw new Exception("开关未切换");
                    }
                    if(((FrameworkElement)host.Children[1]).ActualWidth<400)throw new Exception("右侧工作区过窄。");
                }
                desk.Example();
                Show(host,1280,760,Path.Combine(directory,"双栏控制台.png"));
                Show(host,990,580,Path.Combine(directory,"窄窗样例.png"));
            }
            finally {desk.Close();}
        }
        static void Show(Grid grid,int width,int height,string file)
        {
            grid.Background=(Brush)new BrushConverter().ConvertFromString("#F7F6F2");
            grid.Measure(new Size(width,height));grid.Arrange(new Rect(0,0,width,height));grid.UpdateLayout();
            var output=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            output.Render(grid);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(output));
            using(var stream=File.Create(file))png.Save(stream);
        }
    }
}
#endif
