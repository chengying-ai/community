using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        static readonly string lightFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"承影轻量托盘.exe");
        // 只启动与本次构建配套的托盘程序，独立编译界面时不加载外部程序。
        internal static bool CheckCompanion()
        {
            using(var expected=Assembly.GetExecutingAssembly().GetManifestResourceStream("tray.sha256"))
            {
                if(expected==null || !File.Exists(lightFile))return false;
                using(var sha=SHA256.Create())
                using(var input=File.OpenRead(lightFile))
                using(var reader=new StreamReader(expected))
                    return string.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),
                        reader.ReadToEnd().Trim(),StringComparison.OrdinalIgnoreCase);
            }
        }
        void LightTray()
        {
            if(working||sceneCheck!=null||CaptureBusy||pending.Count>0){Info("请等当前任务结束，或先取消处理。");return;}
            if(Unsaved()){Info("还有未应用的设置，请先保存或撤销。");return;}
            if(runtime==null){OpenChild(5);Info("请先选择直播伴侣启动器。");return;}
            if(!runtime.CanControl || !string.Equals(runtime.Build,MateConfig.Supported,StringComparison.Ordinal))
                {Info("轻量模式目前仅支持直播伴侣 "+MateConfig.Supported+"。");return;}
            if(!CheckCompanion()) {Info("请完整解压同一版压缩包，确保两个 EXE 在同一目录。");return;}
            if(OnlyAi){Info("请先切回完整模式。");return;}
            if(!Choice(HideInGame) && !Enabled(TaskSchedulerEngine.Hardware)){Info("先开启「进入游戏时收起伴侣」或「限制硬件检测占用」，再切换。");return;}
            string mode=active?"轻量模式只接手游戏时收起和展开伴侣、窗口快捷键、硬件检测优先级。主程序节能、内存回收和四项直播保障会暂停。":"尚未开启。切换后可右键托盘图标，启用游戏收起和硬件检测优化。";
            if(!Confirm("切换到轻量托盘（实验）？\n\n"+mode+
                "\n完整控制台将退出，停止资源指标采样。未保存的界面选择将丢弃，已写入的设置不变。"+
                "\n\n双击系统托盘图标返回控制台，返回时会停止临时策略。"))return;
            if(!StartTray(runtime.LauncherPath)) {Info("轻量托盘没有就绪，已保留当前控制台。");return;}
            options["已开启优化"]=false;
            try{SaveOptions();}catch(Exception){ }
            FinishExit();
        }

        internal bool StartTray(string launcherPath)
        {
            if(!CheckCompanion())return false;
            string signal=@"Local\Chengying.Switch."+Guid.NewGuid().ToString("N");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,signal))
            using(var currentProcess=Process.GetCurrentProcess())
            {
                var start=new ProcessStartInfo(lightFile){UseShellExecute=false, WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory};
                int mask=(active?1:0)|(Choice(HideInGame)?2:0)|(Choice(ShowAfterGame)?4:0)|(Enabled(TaskSchedulerEngine.Hardware)?8:0)|(shortcut?16:0);
                start.EnvironmentVariables["CY_LAUNCHER"]=launcherPath;
                start.EnvironmentVariables["CY_GAME"]=GameListText();
                start.EnvironmentVariables["CY_FLAGS"]=mask.ToString();
                start.EnvironmentVariables["CY_PARENT"]=currentProcess.Id.ToString();
                start.EnvironmentVariables["CY_READY"]=signal;
                using(var child=Process.Start(start))
                {
                    return child!=null && ready.WaitOne(3500) && !child.HasExited;
                }
            }
        }
    }
}
