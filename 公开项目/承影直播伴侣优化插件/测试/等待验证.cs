#if WITH_UI
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Chengying.Tests
{
    public static class WaitingTests
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("待保存记录验证失败，" + what);
        }
        static void Refused(Action action, string what)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            catch (InvalidOperationException) { return; }
            catch (IOException) { return; }
            throw new Exception("待保存记录应拒绝" + what);
        }
        static WaitingIntent Reload(WaitingIntent intent, string dir)
        {
            intent.Store(dir);
            intent.Store(dir); // 跨会话再次等待，原子更新已有记录。
            var path = WaitingIntent.Record(dir, intent.Section);
            var bytes = File.ReadAllBytes(path);
            Check(bytes.Length < 4096 && !Encoding.UTF8.GetString(bytes).Contains(intent.Folder), "含原文或记录过大");
            var broken = (byte[])bytes.Clone();
            broken[broken.Length - 1] ^= 1;
            Refused(() => WaitingIntent.Decode(intent.Section, broken), "损坏的本机记录");
            Refused(() => WaitingIntent.Decode(WaitingIntent.Sections.First(x => x != intent.Section), bytes), "错分区");
            return WaitingIntent.Decode(intent.Section, bytes);
        }
        public static void Run(string tempRoot)
        {
            string root = Path.Combine(tempRoot, "等待模拟_" + Guid.NewGuid().ToString("N"));
            string records = Path.Combine(root, "临时记录");
            string wb = Directory.CreateDirectory(Path.Combine(root,"WBStore")).FullName;
            string storage = Directory.CreateDirectory(Path.Combine(root,"storage")).FullName;
            string settings = Path.Combine(storage, "settings.json");
            string atom = Path.Combine(storage, "live-atom-settings.json");
            string lab = Path.Combine(wb, "mateLabStore.json");
            string source = Path.Combine(wb, "sourceStore.json");
            string settingsText = @"{""resolution"":[1280,720],""fps"":60,""bitrate"":6000,""preset"":""p3"",
                ""videoEnc"":""H264_NVENC_EX"",""rateControl"":""CBR"",""lookAhead"":true,""psychoVisualTuning"":false,
                ""Bframes"":2,""useBFrame"":true,""isVertical"":false,""useDualHorizontal"":false,""liveAtoms"":[]}";
            File.WriteAllText(settings, settingsText);
            File.WriteAllText(atom, "{}");
            File.WriteAllText(lab,"{\"mateLabStore\":{\"enableAISummary\":true,\"enableVoiceTrigger\":false},\"private\":\"" +
                new string('x', 12000) + "\"}");
            File.WriteAllText(source, @"{""sourceStore"":{""currentScene"":""studio"",""sceneSource"":{""studio"":{
              ""order"":[""visible1"",""hidden1""],""groupOrder"":[""visible1"",""hidden1""],""data"":{
              ""visible1"":{""type"":""image"",""visible"":true,""payload"":{}},
              ""hidden1"":{""type"":""image"",""visible"":false,""payload"":{}}}}}}}");
            bool busy = true;
            string version = MateConfig.Supported;
            Func<ConfigPlan> plan = () => MateConfig.NewPlan(() => version, () => busy);
            var originals = new[]{ settings, atom, lab, source }.ToDictionary(p => p, p => File.ReadAllBytes(p));
            var features = MateFeatures.Read(wb, plan());
            features.Choose(features["enableAISummary"], false);
            features.Choose(features["enableVoiceTrigger"], true);
            var f = Reload(WaitingIntent.Features(features, features.Prepare()), records);
            var quality = QualityManager.Scan(settings, plan());
            var draft = quality.Original.Copy();
            draft.Preset = "p1"; draft.Fps = 30; draft.Rate = "VBR"; draft.LookAhead = false;
            draft.Details = true; draft.BFrames = 1;
            var change = QualityManager.Prepare(quality, draft, false, true);
            var q = Reload(WaitingIntent.Quality(quality.Original, draft, change), records);
            var capture = CapturePlan.Read(source, plan());
            bool[] picks = { true, false, false, false, false, false };
            var c = Reload(WaitingIntent.Capture(capture, picks), records);
            Check(!f.Rebuild(wb, plan(), true).Plan.CanWrite && !q.Rebuild(storage, plan(), false).Plan.CanWrite &&
                !c.Rebuild(wb, plan(), true).Plan.CanWrite, "伴侣运行中不应写入");
            busy = false;
            var resumed = f.Rebuild(wb, plan(), true);
            Check(resumed.Plan.CanWrite && resumed.Plan.Changes.Count == 2 &&
                resumed.Plan.Changes.Any(x => x.Id == "enableAISummary" && x.After == "关闭") &&
                resumed.Plan.Changes.Any(x => x.Id == "enableVoiceTrigger" && x.After == "开启"), "开关恢复有误");
            Check(q.Rebuild(storage, plan(), false).Plan.Changes.Count == 6, "画质六个档位未准确恢复");
            Check(c.Rebuild(wb, plan(), true).Picks.SequenceEqual(picks), "场景恢复有误");
            Check(originals.All(x => File.ReadAllBytes(x.Key).SequenceEqual(x.Value)), "只重建预览就写了配置");
            Refused(() => q.Rebuild(storage, plan(), true), "绕过画质保护");
            Refused(() => c.Rebuild(storage, plan(), false), "错误目录");
            version = "其他版本";
            Refused(() => f.Rebuild(wb, plan(), false), "不匹配的构建");
            version = MateConfig.Supported;
            File.AppendAllText(lab, " ");
            File.AppendAllText(atom, " ");
            File.AppendAllText(source, " ");
            Refused(() => f.Rebuild(wb, plan(), false), "待保存期间修改的伴侣功能");
            Refused(() => q.Rebuild(storage, plan(), false), "待保存期间修改的主画面");
            Refused(() => c.Rebuild(wb, plan(), false), "待保存期间修改的场景");
            Refused(() => WaitingIntent.Record(records, "其他功能"), "未定义的动作");
        }
    }
}
#endif
