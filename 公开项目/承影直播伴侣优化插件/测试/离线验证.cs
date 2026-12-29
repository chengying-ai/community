using System;
using System.IO;
namespace Chengying.Tests
{
    internal class TestEntry
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                string folder = Path.GetFullPath(args[0]);
                Action<string,Action<string>> check = (name,test) => {test(folder); Console.WriteLine("通过　" + name);};
                check("窗口、调度和进程采样", RuntimeTests.Run);
                check("日志摘要", SignalTests.Run);
                check("配置与复原", ConfigTests.Run);
                check("场景检查和副本", SceneTests.Run);
                check("主程序与后台调度",SchedulingTests.Run);
                check("内存管理",MemoryTests.Run);
                check("游戏与窗口",WindowTests.Run);
                check("直播保障",GuardTests.Run);
                check("伴侣 AI",AiTests.Run);
                check("画质与保护",QualityTests.Run);
                check("伴侣功能",FeatureTests.Run);
                if (args.Length>1 && args[1]!="-" && !String.IsNullOrEmpty(args[1])) Environment.SetEnvironmentVariable("PATH", Path.GetFullPath(args[1]) + ";" + Environment.GetEnvironmentVariable("PATH"));
                if (args.Length>2 && args[2]=="True") Console.WriteLine("已跳过素材测试");
                else {
                    check("素材与透明合图", MediaTests.Run);
                    check("图文与循环视频转换", ArtTests.Run);
                    check("场景视频应用与还原", CaptureTests.RunVideo);
                }
#if WITH_UI
                check("等待保存与恢复",WaitingTests.Run);
                check("桌面页面和状态", DesktopTests.Run);
                check("关闭选择、托盘恢复和直接退出", CloseTests.Run);
#endif
                return 0;
            }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
