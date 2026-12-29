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
        internal void TestNavigation(string folder,Action screenshot)
        {
            var dir=Directory.CreateDirectory(Path.Combine(folder,"导航样本-"+Guid.NewGuid().ToString("N"))).FullName;
            string store=Directory.CreateDirectory(Path.Combine(dir,"WBStore")).FullName;
            string video=Directory.CreateDirectory(Path.Combine(dir,"storage")).FullName;
            string gifts=Path.Combine(store,"messageStyleStore.json");
            string lab=Path.Combine(store,"mateLabStore.json");
            string gameSource=Path.Combine(store,"sourceStore.json");
            string settings=Path.Combine(video,"settings.json");
            File.WriteAllText(gifts,@"{""messageStyleStore"":{""newMessageSetting"":{""showGiftEffect"":true,""showNormalGiftEffect"":true,""showFaceGiftEffect"":true,""showFlyMicGiftEffect"":true}}}");
            File.WriteAllText(lab,@"{""mateLabStore"":{""enableAISummary"":true}}");
            File.WriteAllText(gameSource,@"{""sourceStore"":{}}");
            File.WriteAllText(settings,@"{""videoEnc"":""other"",""fps"":60,""resolution"":[1920,1080]}");
            bool busy=false;
            previewReader=(p,r)=>MateConfig.Inspect(p,r,()=>MateConfig.Supported,()=>busy);
            Action<bool,string> require=(ok,why)=>{if(!ok)throw new Exception(why);};
            Action<Button> click=b=>{require(b!=null && b.IsEnabled,"按钮缺失或不可用");b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
            foreach(string path in new[]{gifts,lab,gameSource,settings})
            {
                click(Section(1));ReadConfig(path);
                require(plan!=null && backButton!=null && pageTools.Visibility==Visibility.Visible,"详情页无固定返回入口");
                require(!Object.ReferenceEquals(pageTools.Parent,body),"返回按钮不应包含在滚动区");
                click(backButton);
                require(plan==null && selected.Count==0 && current==1 && SceneButton(body,"检查动效")!=null,"未回到设置根目录");
                ReadConfig(path);click(Section(1));
                require(plan==null && backButton==null,"重按设置未回到首页");
                ReadConfig(path);click(Section(0));click(Section(1));
                require(plan==null && backButton==null,"跨栏返回错误");
            }
            ReadConfig(gifts);
            require(plan.Changes.Count==4 && selected.Count==1 && applyButton.IsEnabled,"礼物详情初始化错误");
            screenshot();
            click(SceneButton(configActions,"清空勾选"));
            require(plan!=null && !applyButton.IsEnabled && configSwitches.All(b=>b.IsChecked==false),"清空误退出或仍可提交");
            ReadConfig(null);
            require(plan.FilePath==gifts && selected.Count==0,"取消选文件丢失草稿");
            busy=true; click(SceneButton(pageTools,"重新扫描"));
            require(plan.FilePath==gifts && !plan.CanWrite && selected.Count==0,"重扫未保留来源或只读状态误写");
            busy=false;click(SceneButton(pageTools,"重新扫描"));
            require(plan.CanWrite && selected.Count==1,"重扫未恢复可选状态");
            OpenChild(5);OpenChild(6);click(backButton);
            require(current==5,"诊断返回未恢复连接设置");click(backButton);
            require(current==1 && plan!=null,"跨层回退丢失页面");
            File.WriteAllText(gifts,"{");
            click(SceneButton(pageTools,"重新扫描"));
            require(plan==null && current==1 && selected.Count==0,"失败后仍有过期方案");
            previewReader=null;
            Root(0);
            foreach(var top in tabs)
            {
                int id=(int)top.Tag;click(top);
                require(current==id && history.Count==0,"栏目打开错误 "+id);
                OpenChild(19);click(backButton);
                require(current==id,"从使用说明返回错误 "+id);
            }
            Root(0);
            foreach(int id in new[]{13,14,15,16,17,21})
            {
                OpenChild(id);
                require(current==id && backButton!=null,"缺少详情返回 "+id);
                click(backButton);
                require(current==0,"详情未正确返回首页 "+id);
            }
            click(Section(7));
            require(current==7 && switches.Count==5 && Master.All(x=>switches.ContainsKey(x[0])),"主程序五个开关未完整展示");
            click(Section(20));
            require(current==20 && switches.Count==5 && Helpers.All(x=>switches.ContainsKey(x[0])),"后台五项未完整展示");
            options["推流优先"]=true;options["允许降低画质"]=true;
            QuickOptimize();
            require(Enabled("推流优先") && Enabled("允许降低画质") && Master.Concat(Helpers).All(x=>Enabled(x[0])),"一键优化漏项或覆盖画质保障");
            SetAiOnly(true); require(!active && OnlyAi,"仅 AI 模式没有停止调度"); SetAiOnly(false);
            active=false;
            int applied=0,cancelled=0;
            var start=DateTime.UtcNow;
            Defer("测试配置",()=>applied++,()=>cancelled++);
            CheckWaiting(start,true);CheckWaiting(start.AddSeconds(5),false);CheckWaiting(start.AddSeconds(14),false);
            require(applied==0,"提前写入");CheckWaiting(start.AddSeconds(18),false);
            require(applied==1 && pending.Count==0,"未按时处理等待中的修改");
            Defer("取消测试",()=>applied++,()=>cancelled++);CancelWait("取消测试");require(cancelled==1 && pending.Count==0 && applied==1,"取消失败");
            options.Clear();ReadOptions(null);
            Root(0);
        }

        internal void Example()
        {
            game="演示游戏.exe"; automatic=true; lower=true; active=true;
            foreach(var option in Master)options[option[0]]=true;
            Navigate(0);
            homeMaster.Text="5 / 5 项已选　已调整 3 个任务";
            windowButton.Content="展开伴侣";windowButton.IsEnabled=true;launch.Content="伴侣已打开";launch.IsEnabled=false;
            overview.Text="已开启优化";homeAi.Text="已开启限制，等待确认";homeVideo.Text="1920 × 1080　60 帧　HEVC";homeGame.Text="已识别游戏";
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
                string[] titles={"首页","伴侣设置","场景检查","素材工坊","备份还原","连接设置","推流诊断","主程序优化","内存管理","直播保障","采集与素材","直播画质","伴侣功能","伴侣进程","游戏识别","直播详情","AI状态","推流状态","窗口与游戏","帮助","后台进程","回收记录"};
                for(int i=0;i<titles.Length;i++)
                {
                    desk.Navigate(i);
                    Show(host,1280,760,Path.Combine(directory,titles[i]+".png"));
                    if(i==7)
                    {
                        var container=(DockPanel)host.Children[1];
                        var panel=(StackPanel)container.Children.OfType<ScrollViewer>().Single().Content;
                        var toggle=panel.Children.OfType<Border>().Select(b=>b.Child as DockPanel).Where(p=>p!=null)
                            .SelectMany(p=>p.Children.OfType<StackPanel>()).SelectMany(p=>p.Children.OfType<CheckBox>()).Last();
                        toggle.IsChecked=true;
                        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                        if(!panel.Children.OfType<Border>().Select(b=>b.Child as DockPanel).Where(p=>p!=null)
                            .SelectMany(p=>p.Children.OfType<StackPanel>()).SelectMany(p=>p.Children.OfType<CheckBox>()).Any(c=>c.IsChecked==true))throw new Exception("开关未切换");
                    }
                    if(((FrameworkElement)host.Children[1]).ActualWidth<400)throw new Exception("右侧工作区过窄。");
                }
                desk.TestNavigation(directory,()=>Show(host,1264,755,Path.Combine(directory,"礼物详情.png")));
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
