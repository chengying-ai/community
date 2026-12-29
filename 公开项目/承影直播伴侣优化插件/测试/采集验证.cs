using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Chengying.Tests
{
    public static class CaptureTests
    {
        const string Game = @"{""type"":""game"",""payload"":{""fpsLimit"":false,""fps"":30,""windowInfos"":[{""handle"":121,""executable"":""模拟.exe""}]}}";
        const string Caption = @"{""type"":""text"",""transform"":{""size"":{""x"":80,""y"":40},""translateX"":40,""translateY"":10},
            ""payload"":{""text"":""HELLO"",""color"":""#FFFFFF"",""fontFamily"":""Arial"",""fontSize"":14}}";
        const string Hidden = @"{""type"":""image"",""visible"":false,""payload"":{}}";
        const string Quiet = @"{""type"":""media"",""payload"":{""audioRender"":true,""audio"":{""setting"":{""volume"":0.0,""monitorType"":0}}}}";

        static void Require(bool condition, string message)
        {
            if (!condition) throw new Exception("采集与素材验证失败。" + message);
        }
        static string Scene(params string[] content)
        {
            string order = String.Join(",", content.Select((v,i) => i % 2 == 0 ? JsonPart.Quote(v) : null).Where(v => v != null));
            return "{\"order\":[" + order + "],\"groupOrder\":[" + order + "],\"data\":{" +
                String.Join(",", content.Select((v,i) => i % 2 == 0 ? JsonPart.Quote(v) + ":" + content[i+1] : null)
                    .Where(v => v != null)) + "}}";
        }
        static string Fixture(string folder, string here)
        {
            string wb = Directory.CreateDirectory(Path.Combine(folder, "WBStore")).FullName;
            string st = Directory.CreateDirectory(Path.Combine(folder, "storage")).FullName;
            File.WriteAllText(Path.Combine(st, "settings.json"),
                @"{""fps"":60,""resolution"":[1280,720],""newVideoEnc"":""H264_NVENC_EX"",""useDualHorizontal"":false}");
            string alt = Scene("other1", Hidden, "other2", Game, "other3", Game);
            string doc = "{\"sourceStore\":{\"currentScene\":\"studio\",\"scenes\":[{\"id\":\"studio\",\"name\":\"模拟场景\"}]," +
                "\"sceneSource\":{\"studio\":" + here + ",\"alt\":" + alt + "}},\"keep\":99887766554433221100998877}";
            string resulting = Path.Combine(wb, "sourceStore.json");
            File.WriteAllText(resulting, doc, new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(wb, "hotkeyStore.json"), @"{""hotkeyStore"":{""toggle"":""hot12""}}");
            return resulting;
        }
        static ConfigPlan Guards()
        {
            return MateConfig.NewPlan(() => MateConfig.Supported, () => false);
        }
        static void Rejected(Action action)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (OperationCanceledException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception("不应允许过期、取消或忙碌状态下写入。");
        }

        public static void Run(string tempRoot)
        {
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "采集验证-" + Guid.NewGuid().ToString("N"))).FullName;
            string set = Scene("single1", Caption, "game1", Game, "game2", Game, "quiet3", Quiet, "note4", Caption,
                "note5", Caption.Replace("HELLO", "WORLD"), "hid6", Hidden, "hot12", Hidden,
                "live7", Quiet.Replace("0.0", "1"), "listen8", Quiet.Replace("\"monitorType\":0", "\"monitorType\":1"));
            string path = Fixture(dir, set);
            byte[] original = File.ReadAllBytes(path);
            bool busy = true;
            var plan = CapturePlan.Read(path, MateConfig.NewPlan(() => MateConfig.Supported, () => busy));
            Require(plan.Count.SequenceEqual(new[] { 2, 2, 1, 3, 0, 1 }), "候选数错误 " + String.Join(",", plan.Count));
#if WITH_UI
            var desk = new ControlDesk(true);
            try { desk.TestCapturePanel(plan); }
            finally { desk.Close(); }
#endif
            bool[] selected = {true, true, true, true, false, true};
            plan.RememberSources(selected);
            Rejected(() => plan.Apply(selected, CancellationToken.None, null));
            busy = false;
            Rejected(() => plan.Apply(selected, new CancellationToken(true), null));
            Require(original.SequenceEqual(File.ReadAllBytes(path)), "处理中断却修改了原配置。");
            string bak = plan.Apply(selected, CancellationToken.None, null);
            var root = JsonPart.Parse(File.ReadAllText(path));
            var scenes = root["sourceStore"]["sceneSource"];
            var data = scenes["studio"]["data"];
            Require(data["game2"] == null && data["hid6"] == null && data["hot12"] != null, "隐藏、重复或热键保护异常。");
            Require(data["game1"]["payload"]["fpsLimit"].Kind == 't' && data["game1"]["payload"]["fps"].Value == "60",
                "游戏采集未跟随直播帧率。");
            Require(data["quiet3"]["payload"]["audioRender"].Kind == 'f' && data["live7"]["payload"]["audioRender"].Kind == 't' &&
                data["listen8"]["payload"]["audioRender"].Kind == 't', "误改可听音轨或遗漏静音音轨。");
            Require(data["single1"]["type"].Value == "image" && data["note4"]["type"].Value == "image" &&
                data["note5"] == null && File.Exists(data["single1"]["payload"]["file"].Value) &&
                File.Exists(data["note4"]["payload"]["file"].Value), "单条文字、相邻图层或副本路径不正确。");
            Require(scenes["alt"]["data"]["other1"] == null && scenes["alt"]["data"]["other3"] != null,
                "其他场景有可见项被处理。");
            Require(root["keep"].Value == "99887766554433221100998877" &&
                scenes["studio"]["order"].Children.Count == data.Children.Count &&
                scenes["studio"]["groupOrder"].Children.Count == data.Children.Count, "原始字段或顺序表不一致。");
            Rejected(() => plan.Apply(selected, CancellationToken.None, null));
            MateConfig.Recover(bak, () => MateConfig.Supported, () => false);
            Require(original.SequenceEqual(File.ReadAllBytes(path)), "恢复未保留原始字节。");
            plan = CapturePlan.Read(path, Guards());
            File.AppendAllText(path, " ");
            Rejected(() => plan.Apply(selected, CancellationToken.None, null));
        }

        public static void RunVideo(string tempRoot)
        {
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "场景视频-" + Guid.NewGuid().ToString("N"))).FullName;
            string original = Path.Combine(dir, "模拟装饰.mp4");
            MediaWorkshop.RunTool("ffmpeg", "-nostdin -v error -n -f lavfi -i testsrc2=s=320x180:r=60:d=1 -c:v libx264 \"" + original + "\"");
            byte[] pixels = File.ReadAllBytes(original);
            string media = "{\"type\":\"media\",\"payload\":{\"loop\":true,\"file\":" + JsonPart.Quote(original) +
                ",\"audioRender\":true,\"audio\":{\"mute\":true}},\"transform\":{\"scaleX\":0.5,\"scaleY\":0.5,\"size\":{\"x\":320,\"y\":180}}}";
            string path = Fixture(dir, Scene("movie01", media, "game2", Game));
            byte[] before = File.ReadAllBytes(path);
            var plan = CapturePlan.Read(path, Guards());
            Require(plan.Count[CapturePlan.Video] == 1, "没有识别出可处理的循环视频。" + plan.ToolError);
            bool[] requests = {false, false, true, false, true, false};
            plan.RememberSources(requests);
            string backupPath = plan.Apply(requests, CancellationToken.None, null);
            var node = JsonPart.Parse(File.ReadAllText(path))["sourceStore"]["sceneSource"]["studio"]["data"]["movie01"];
            string copy = node["payload"]["file"].Value;
            var output = MediaWorkshop.Probe(copy, CancellationToken.None);
            Require(copy != original && output.Width == 160 && output.Height == 90 && output.Fps == 30 &&
                node["payload"]["audioRender"].Kind == 'f' && output.AudioCount == 0 &&
                pixels.SequenceEqual(File.ReadAllBytes(original)), "轻量副本的尺寸或音轨有误。");
            Require(CapturePlan.Read(path, Guards()).Count[CapturePlan.Video] == 0, "重复转换已生成副本。");
            MateConfig.Recover(backupPath, () => MateConfig.Supported, () => false);
            Require(before.SequenceEqual(File.ReadAllBytes(path)), "循环视频配置未恢复。");
        }
    }
}
