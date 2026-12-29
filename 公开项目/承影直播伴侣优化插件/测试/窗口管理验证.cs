using System;
namespace Chengying.Tests
{
    public static class WindowTests
    {
        static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
        public static void Run(string folder)
        {
            var sources=new GameSources();
            Check(sources.Add(@"C:\游戏\我的游戏.exe"),"应能添加游戏主程序");
            Check(!sources.Add("我的游戏.EXE") && !sources.Add("FooLauncher.exe") &&
                !sources.Add("OBS64.exe") && !sources.Add("错误文件.txt"),"重复及非游戏程序应拦截");
            Check(sources.Add("第二个.exe"),"添加多个游戏失败");
            var saved=sources.Text(); sources.Load(saved,"第二个.exe");
            Check(sources.Manual.Count==2 && sources.Detect("我的游戏.exe",false,null,null)=="手动添加","名单丢失");
            Check(sources.Detect("CS2.exe",false,null,null)=="常见游戏","内置名单错误");
            Check(sources.Detect("steam.exe",true,null,null)=="","启动器误判为游戏");
            Check(sources.Detect("用户程序.exe",false,@"C:\SteamApps\Common\示例\用户程序.exe","UnityWndClass")=="游戏窗口和安装目录","未识别游戏窗口");
            Check(sources.Detect("用户程序.exe",false,@"C:\Editor\用户程序.exe","UnityWndClass")=="","仅凭窗口类型误判");
            Check(sources.Detect("用户程序.exe",false,@"C:\SteamApps\Common\用户程序.exe","Chrome_WidgetWin_1")=="","仅凭目录误判");
            Check(sources.Detect("自有游戏.exe",true,null,null)=="伴侣正在采集","未使用已核对的游戏采集记录");
            string data=@"{""sourceStore"":{""currentScene"":""a"",""sceneSource"":{""a"":{""data"":{
                ""g"":{""type"":""game"",""payload"":{""windowInfos"":[{""executable"":""游戏.exe""}]}},
                ""h"":{""type"":""game"",""visible"":false,""payload"":{""exe"":""隐藏.exe""}},
                ""j"":{""type"":""game"",""payload"":{""minigame"":true,""exe"":""插件.exe""}}
            }}}}}";
            Check(sources.ReadScene(JsonPart.Parse(data))==1 && sources.Detect("游戏.exe",false,null,null)=="当前场景","当前场景游戏识别错误");

            var t=new WindowTiming();
            Func<long,bool,bool,WindowRequest> step=(now,game,minimized)=>
                t.Evaluate(now,true,game,false,true,false,true,false,true,true,true,minimized);
            Check(step(0,true,false)==WindowRequest.None && t.Delay==2000,"刚进入游戏就收起了");
            Check(step(1999,true,false)==WindowRequest.None && t.Delay==1,"提前收起");
            Check(step(2000,true,false)==WindowRequest.HideGame,"未按时收起");
            t.Mark(WindowRequest.HideGame);
            Check(step(4999,true,true)==WindowRequest.None && !t.HideAssistant,"助手提前最小化");
            step(5000,true,true);
            Check(t.HideAssistant,"助手没有在 5 秒后最小化");
            step(6000,true,true);
            Check(!t.HideAssistant,"助手重复最小化");
            Check(step(7000,false,true)==WindowRequest.None && t.Delay==5000,"切出后没有等 5 秒");
            Check(step(11999,false,true)==WindowRequest.None && step(12000,false,true)==WindowRequest.Expand,"展开时序不符");
            t.Mark(WindowRequest.Expand);
            Check(step(16000,false,true)==WindowRequest.None,"不应展开用户自己收起的窗口");
            step(20000,true,false);
            t.Mark(WindowRequest.HideGame);
            t.ManualOpen();
            Check(step(25000,true,false)==WindowRequest.None,"用户展开后又被收起");
            step(26000,false,false);step(27000,true,false);
            Check(step(29000,true,false)==WindowRequest.HideGame,"新一轮游戏未解除手动保护");
            t.Mark(WindowRequest.HideGame);
            Check(t.Evaluate(30000,false,false,false,true,false,true,false,true,true,true,true)==WindowRequest.None,
                "前台状态未知时误操作");
            Check(t.Evaluate(36000,true,false,false,true,false,true,false,false,false,true,true)==WindowRequest.None,
                "关闭切出恢复后仍展开");
            t=new WindowTiming();
            Func<long,bool,bool,bool,bool,WindowRequest> live=(now,mate,known,isOn,min)=>
                t.Evaluate(now,true,false,mate,known,isOn,false,true,true,false,true,min);
            Check(live(0,false,false,false,false)==WindowRequest.None && live(6000,false,false,false,false)==WindowRequest.None,"未确认开播便操作");
            live(7000,false,true,true,false); live(9000,true,true,true,false);
            Check(live(11000,false,true,true,false)==WindowRequest.None && live(15999,false,true,true,false)==WindowRequest.None,"切回伴侣未重新计时");
            Check(live(16000,false,true,true,false)==WindowRequest.HideLive,"离开伴侣五秒未收起");
            t.Mark(WindowRequest.HideLive);
            Check(live(17000,false,false,false,true)==WindowRequest.None,"开播状态丢失时误恢复");
            Check(live(18000,false,true,false,true)==WindowRequest.Expand,"确认下播后未恢复");
        }
    }
}
