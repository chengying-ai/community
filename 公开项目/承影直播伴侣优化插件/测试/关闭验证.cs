#if WITH_UI
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        string answerForTest, closePicture;
        bool rememberForTest, testClosed;
        int promptCount;
        Exception promptError;

        void PrepareCloseTest(Window prompt, CheckBox check)
        {
            promptCount++;
            prompt.Opacity=0;
            prompt.ShowActivated=false;
            prompt.Loaded+=(s,e)=>Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                try
                {
                    var root=(FrameworkElement)prompt.Content;
                    if(closePicture!=null)
                    {
                        var bitmap=new RenderTargetBitmap((int)root.ActualWidth+48,(int)root.ActualHeight+38,96,96,PixelFormats.Pbgra32);
                        var brush=new VisualBrush(root){Stretch=Stretch.Fill};
                        var visual=new DrawingVisual();
                        using(var dc=visual.RenderOpen()){
                            dc.DrawRectangle(surface,null,new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight));
                            dc.DrawRectangle(brush,null,new Rect(24,20,root.ActualWidth,root.ActualHeight));
                        }
                        bitmap.Render(visual);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
                        using(var output=File.Create(closePicture))png.Save(output);
                        closePicture=null;
                    }
                    if(SceneButton(root,"缩小到托盘").IsEnabled!=TrayReady)throw new Exception("托盘可用性与选项不一致");
                    check.IsChecked=rememberForTest;
                    if(answerForTest==null)prompt.Close();
                    else SceneButton(root,answerForTest).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch(Exception error){promptError=error;prompt.Close();}
            }));
        }
        void TryClose(string answer,bool remember)
        {
            answerForTest=answer;rememberForTest=remember;
            Close();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            if(promptError!=null)throw promptError;
        }
        internal void CheckWindowClose(string directory,bool noTray)
        {
            Opacity=0;ShowInTaskbar=false;ShowActivated=false;
            Closing+=RequestClose;
            Closed+=(s,e)=>testClosed=true;
            if(!noTray)tray=new System.Windows.Forms.NotifyIcon{Visible=true}; // 不设图标，不添加真实托盘入口
            Show();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            if(noTray)
            {
                ReadOptions(new Dictionary<string,string>{{"关闭窗口时","Tray"}});
                TryClose("取消",false);
                if(!IsVisible || promptCount!=1)throw new Exception("托盘不可用时窗口消失");
                TryClose("直接退出",true);
                if(!testClosed || closeBehavior!=CloseBehavior.Exit)throw new Exception("直接退出失败");
                return;
            }
            closePicture=Path.Combine(directory,"关闭窗口.png");
            TryClose(null,true);
            if(!IsVisible || closeBehavior!=CloseBehavior.Ask)throw new Exception("关闭询问框不应记住选择");
            TryClose("取消",true);
            if(!IsVisible || closeBehavior!=CloseBehavior.Ask)throw new Exception("取消后窗口或偏好异常");
            TryClose("缩小到托盘",false);
            if(IsVisible || testClosed || closeBehavior!=CloseBehavior.Ask)throw new Exception("单次缩小到托盘失败");
            OpenDesk();
            TryClose("缩小到托盘",true);
            if(IsVisible || testClosed || closeBehavior!=CloseBehavior.Tray)throw new Exception("记住托盘选项失败");
            OpenDesk();
            TryClose(null,false);
            if(IsVisible || promptCount!=4)throw new Exception("已记住的选择未生效");
            ExitFromTray();
            if(!testClosed || promptCount!=4)throw new Exception("从托盘退出不应再次弹窗");
        }
        internal void CheckRememberedExit()
        {
            ReadOptions(new Dictionary<string,string>{{"关闭窗口时","Exit"}});
            Opacity=0;ShowInTaskbar=false;ShowActivated=false;
            Closing+=RequestClose;
            Closed+=(s,e)=>testClosed=true;
            Show();Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            TryClose(null,false);
            if(!testClosed || promptCount!=0)throw new Exception("记住直接退出后仍在询问");
        }
    }
}
namespace Chengying.Tests
{
    internal static class CloseTests
    {
        internal static void Run(string directory)
        {
            new ControlDesk(true).CheckWindowClose(directory,false);
            new ControlDesk(true).CheckWindowClose(directory,true);
            new ControlDesk(true).CheckRememberedExit();
        }
    }
}
#endif
