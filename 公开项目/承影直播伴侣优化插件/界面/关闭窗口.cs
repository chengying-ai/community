using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        enum CloseBehavior { Ask, Tray, Exit }
        CloseBehavior closeBehavior;
        bool choosingClose, closingNow;
        bool TrayReady { get { return tray!=null && tray.Visible; } }

        static CloseBehavior ParseBehavior(string value)
        {
            return value=="Tray" ? CloseBehavior.Tray : value=="Exit" ? CloseBehavior.Exit : CloseBehavior.Ask;
        }
        void SaveBehavior(CloseBehavior next)
        {
            var old=closeBehavior;
            closeBehavior=next;
            try { SaveOptions(); }
            catch { closeBehavior=old;throw; }
        }

        void CloseSetting()
        {
            var mode=new ComboBox {
                ItemsSource=new[]{"每次询问","缩小到托盘","直接退出"},
                SelectedIndex=(int)closeBehavior,MinWidth=146,MinHeight=40,
                Padding=new Thickness(12,6,12,6),VerticalContentAlignment=VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(mode,"关闭窗口时");
            mode.SelectionChanged+=(s,e)=>{
                if(mode.SelectedIndex<0 || mode.SelectedIndex==(int)closeBehavior)return;
                Safe(()=>{
                    try { SaveBehavior((CloseBehavior)mode.SelectedIndex); }
                    finally { mode.SelectedIndex=(int)closeBehavior; }
                    Info("已保存。下次点右上角的 × 时生效。");
                });
            };
            Row("关闭窗口时","缩小到托盘后，优化继续运行。双击托盘图标可重新打开。",mode);
        }

        // 先让本次 Closing 返回，再弹出选择或改变窗口可见性。
        void RequestClose(object sender,CancelEventArgs e)
        {
            if(closingNow)return;
            e.Cancel=true;
            if(choosingClose || exitAfterCancel || Dispatcher.HasShutdownStarted)return;
            choosingClose=true;
            Dispatcher.BeginInvoke(new Action(()=>{
                try { if(IsLoaded)Safe(ChooseClose); }
                finally { choosingClose=false; }
            }));
        }
        void ChooseClose()
        {
            var action=closeBehavior;
            bool remember=false;
            if(action==CloseBehavior.Ask || (action==CloseBehavior.Tray && !TrayReady))
            {
                action=AskHowToClose(out remember);
                if(action==CloseBehavior.Ask)return;
            }
            if(action==CloseBehavior.Tray)
            {
                if(!TrayReady){Info("托盘图标不可用，窗口已保留。");return;}
                if(remember)SaveBehavior(action);
                if(current==5 && remember)Navigate(5);
                WindowState=WindowState.Minimized;
                return;
            }
            ConfirmExit(remember);
        }

        CloseBehavior AskHowToClose(out bool remember)
        {
            var answer=CloseBehavior.Ask;
            var dialog=new Window {
                Owner=this,Title="关闭窗口",Width=460,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,Background=surface,Foreground=ink,FontFamily=FontFamily,
                FontSize=15,UseLayoutRounding=true
            };
            var content=new StackPanel {Margin=new Thickness(24,20,24,18)};
            dialog.Content=content;
            content.Children.Add(Label("关闭后，插件还要继续运行吗？",20,true));
            var hint=Label(TrayReady?"缩小到托盘后，优化和素材处理会继续。\n双击托盘图标可重新打开插件。":
                "托盘图标不可用。可以取消并保留窗口，或直接退出插件。",14,false,muted);
            hint.LineHeight=22;hint.Margin=new Thickness(0,10,0,8);content.Children.Add(hint);
            var stop=Label("直接退出会停止优化，不会关闭直播伴侣。",14,false,muted);
            stop.LineHeight=22;content.Children.Add(stop);
            var check=new CheckBox { Content="记住我的选择",Padding=new Thickness(6,0,0,0),
                VerticalContentAlignment=VerticalAlignment.Center,MinHeight=35,Margin=new Thickness(0,12,0,0) };
            content.Children.Add(check);
            content.Children.Add(Label("以后可在「连接设置 → 关闭窗口时」更改。",13,false,muted));
            var bar=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
                Margin=new Thickness(0,21,0,0)};
            var cancel=Btn("取消",()=>{dialog.DialogResult=false;});
            cancel.IsCancel=true;
            var quit=Btn("直接退出",()=>{answer=CloseBehavior.Exit;dialog.DialogResult=true;});
            var hide=Btn("缩小到托盘",()=>{answer=CloseBehavior.Tray;dialog.DialogResult=true;},true);
            hide.IsEnabled=TrayReady;
            quit.Margin=hide.Margin=new Thickness(9,0,0,0);
            bar.Children.Add(cancel);bar.Children.Add(quit);bar.Children.Add(hide);
            content.Children.Add(bar);
#if WITH_UI
            if(testing)PrepareCloseTest(dialog,check);
#endif
            if(dialog.ShowDialog()!=true)answer=CloseBehavior.Ask;
            remember=answer!=CloseBehavior.Ask && check.IsChecked==true;
            return answer;
        }

        // 托盘菜单的“退出”是明确的退出指令，不再应用窗口关闭偏好。
        void ExitFromTray()
        {
            if(choosingClose || closingNow || exitAfterCancel)return;
            if(!IsVisible && (pending.Count>0 || working || CaptureBusy || Unsaved()))OpenDesk();
            choosingClose=true;
            try { Safe(()=>ConfirmExit(false)); }
            finally { choosingClose=false; }
        }
        void ConfirmExit(bool remember)
        {
            if(pending.Count>0 && !Confirm("还有设置在等待保存。下次启动插件时，会询问是否继续。现在退出吗？"))return;
            if(Unsaved() && !Confirm("还有没点「应用」的选择。退出会放弃这些选择，已经保存的内容不受影响。确定退出吗？"))return;
            if((working || CaptureBusy) && !Confirm("素材还在处理。取消本次处理并退出插件？原素材不会被修改。"))return;
            if(remember)SaveBehavior(CloseBehavior.Exit);
            if(!working && !CaptureBusy){FinishExit();return;}
            exitAfterCancel=true;
            IsEnabled=false;
            Info("正在停止本次任务，清理后退出。");
            CancelMedia();CancelCapture();
        }
        void FinishExit()
        {
            if(closingNow)return;
            closingNow=true;
            try { Close(); }
            finally { closingNow=false; }
        }
    }
}
