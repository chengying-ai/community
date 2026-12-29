using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        // 顶栏永远进入该栏目首页。子页面按来源退回；内容刷新不会改变返回路径。
        readonly Stack<Tuple<int,double>> history = new Stack<Tuple<int,double>>();
        readonly DockPanel pageTools = new DockPanel { LastChildFill=false, Margin=new Thickness(2,12,6,0) };
        Button backButton;
        bool exitAfterCancel;
        int lastSceneOffset;
        void Root(int page)
        {
            if(page==2 && report!=null && (remove.Count>0||replace!=null) &&
                !Confirm("返回场景首页会清空未保存的标记。确定返回吗？"))return;
            history.Clear();
            ResetConfig();
            if(page==2 || report==null && sceneCheck!=null) ResetScene();
            Navigate(page);
            scroll.ScrollToTop();
        }
        void OpenChild(int page)
        {
            if(current==page)return;
            if(history.Any(x=>x.Item1==page)){
                Tuple<int,double> match;
                do{match=history.Pop();}while(match.Item1!=page);
                Navigate(page);scroll.ScrollToVerticalOffset(match.Item2);return;
            }
            history.Push(Tuple.Create(current,scroll.VerticalOffset));
            Navigate(page);
            scroll.ScrollToTop();
        }
        void Back()
        {
            if(current==1 && plan!=null){ResetConfig();Navigate(1);scroll.ScrollToTop();return;}
            if(current==2 && (report!=null||sceneCheck!=null)){
                if((remove.Count>0||replace!=null)&&!Confirm("返回会清空未保存的标记，确定继续吗？"))return;
                ResetScene();Navigate(2);return;
            }
            if(history.Count!=0)
            {
                var previous=history.Pop();
                Navigate(previous.Item1);
                scroll.ScrollToVerticalOffset(previous.Item2);
                return;
            }
            if(current==3 && !working)
            {
                if((movie!=null || layers.Count>0) && !Confirm("清空本页选择并返回素材工坊？已经生成的文件会保留。"))return;
                ResetMedia();Navigate(3);scroll.ScrollToTop();
                return;
            }
            Root(0);
        }
        void Tool(Button b,Dock dock)
        {
            b.Margin=new Thickness(dock==Dock.Right?8:0,0,0,0);
            DockPanel.SetDock(b,dock);pageTools.Children.Add(b);
        }
        void UpdateTools()
        {
            pageTools.Children.Clear();
            backButton=null;
            string parent=null;
            if(current==1 && plan!=null)parent="伴侣设置";
            else if(current==2 && (report!=null||sceneCheck!=null))parent="场景检查";
            else if(history.Count>0)
            {
                int id=history.Peek().Item1;
                parent=id<pages.Length?pages[id]:id==5?"连接设置":"推流诊断";
            }
            else if(current==3 && !working && (images || movie!=null || result!=null || layers.Count>0 || mediaError!=null))parent="素材工坊";
            else if(current==5||current==6)parent="运行优化";
            pageTools.Visibility=parent==null?Visibility.Collapsed:Visibility.Visible;
            if(parent==null)return;
            backButton=Btn("←  返回"+parent,Back);
            backButton.ToolTip="Esc 或 Alt + ←";
            Tool(backButton,Dock.Left);
            if(current==1 && plan!=null)
            {
                Tool(Btn("换文件",ScanConfig),Dock.Right);
                Tool(Btn("重新扫描",()=>ScanFile(plan.FilePath,referenceFile)),Dock.Right);
            }
        }
        void BackKey(object sender,KeyEventArgs e)
        {
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control)
            {
                e.Handled=true;
                Safe(()=> {
                    var b=current==1?applyButton:(FindApply(configActions)??FindApply(body));
                    if(b!=null && b.IsEnabled)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else Info("本页没有待应用的修改。");
                });return;
            }
            if(backButton!=null && (key==Key.Escape || (key==Key.Left && Keyboard.Modifiers==ModifierKeys.Alt)))
            {
                e.Handled=true;Safe(Back);
            }
        }
        static Button FindApply(DependencyObject container)
        {
            var b=container as Button;
            if(b!=null && b.Content is string && ((string)b.Content).StartsWith("应用"))return b;
            foreach(var item in LogicalTreeHelper.GetChildren(container)){
                var child=item as DependencyObject;
                if(child==null)continue;
                var hit=FindApply(child);
                if(hit!=null)return hit;
            }
            return null;
        }
        bool Unsaved()
        {
            if(!Waiting("直播画质") && QualityPending())return true;
            if(!Waiting("伴侣功能") && featureSet!=null && featureSet.Changed>0)return true;
            if(!Waiting("采集与素材") && capturePicks.Any(v=>v))return true;
            if(windowDraft!=null && windowDraft.Any(x=>x.Key!=LoginStart && Choice(x.Key)!=x.Value))return true;
            return guardDraft!=null && guardDraft.Any(x=>Enabled(x.Key)!=x.Value);
        }
        void RequestClose(object sender,System.ComponentModel.CancelEventArgs e)
        {
            if(pending.Count>0 && !exitAfterCancel)
            {
                if(!IsVisible)OpenDesk();
                if(!Confirm("还有设置在等待保存。下次启动插件时，会询问是否继续。现在退出吗？")){e.Cancel=true;return;}
            }
            if(!working && !CaptureBusy)
            {
                if(!testing && !exitAfterCancel && Unsaved() && !Confirm("还有没点「应用」的选择。退出会放弃这些选择，已经保存的内容不受影响。确定退出吗？"))e.Cancel=true;
                return;
            }
            e.Cancel=true;
            if(exitAfterCancel)return;
            if(!IsVisible)OpenDesk();
            if(Confirm("素材还在处理。取消本次处理并退出插件？原素材不会被修改。"))
            {
                if(!working && !CaptureBusy){e.Cancel=false;return;}
                exitAfterCancel=true;
                Info("正在停止本次任务，清理后退出。");
                CancelMedia();CancelCapture();
            }
        }
        void MediaFinished()
        {
            if(exitAfterCancel && !working && !CaptureBusy)Dispatcher.BeginInvoke(new Action(Close));
        }
        void OpenFolder(string file)
        {
            string path=Path.GetFullPath(file);
            if(path.StartsWith(@"\\") || !File.Exists(path))throw new IOException("找不到本机文件，请检查文件位置。");
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                "/select,\""+path+"\""){UseShellExecute=false});
        }
    }
}
