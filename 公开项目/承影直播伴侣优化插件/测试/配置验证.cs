using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Chengying.Tests
{
    public static class ConfigTests
    {
        private static void Assert(bool passed, string message)
        {
            if (!passed) throw new Exception("配置验证失败，" + message);
        }

        private static void Denied(Action test, string message)
        {
            try { test(); }
            catch (IOException) { return; }
            catch (InvalidDataException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception("配置验证失败，应拒绝" + message);
        }

        private static string FileOf(string dir, string name, string json)
        {
            string path = Path.Combine(dir, name);
            File.WriteAllText(path, json, new UTF8Encoding(false));
            return path;
        }

        // 全部使用构造的 JSON 和模拟的伴侣运行状态，无需安装伴侣。
        public static void Run(string tempRoot)
        {
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "离线配置_" + Guid.NewGuid().ToString("N"))).FullName;
            bool running = false;
            string version = MateConfig.Supported;
            Func<string> probe = () => version;
            Func<bool> busy = () => running;
            Func<string, ConfigPlan> scan = path => MateConfig.Inspect(path, null, probe, busy);

            string text = "{\r\n \"mateLabStore\":{\"enableAISummary\":true, \"enableAiComment\":true,"
                + "\"enableVoiceTrigger\":false,\"gameHighlightEnabled\":true,\"gameHighlightBacktrackingEnabled\":1},"
                + "\"note\":\"\\u4e2d\", \"id\":9007199254740993, \"other\":{\"enableAISummary\":true}\r\n}";
            string lab = Path.Combine(dir, "mateLabStore.json");
            File.WriteAllText(lab, text, new UTF8Encoding(true));
            byte[] before = File.ReadAllBytes(lab);
            var plan = scan(lab);
            Assert(!MateConfig.Scan(lab, "").CanWrite, "未知版本应只读");
            Assert(plan.CanWrite && plan.Changes.Count == 3 && !plan.Changes.Any(i => i.Recommended), "可选功能清单错误");
            Denied(() => MateConfig.Apply(plan, new[] { "伪造字段" }), "伪造的选项");
            version = "13.6.2.0";
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "扫描后的版本变化");
            version = MateConfig.Supported;
            running = true;
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "扫描后启动伴侣");
            running = false;
            var backup = MateConfig.Apply(plan, new[] { "enableAiComment" });
            var expected = text.Replace("\"enableAiComment\":true", "\"enableAiComment\":false");
            Assert(File.ReadAllText(lab) == expected && File.ReadAllBytes(lab)[0] == 239, "原文格式、长整数或 BOM 被改动");
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "复用过期预览");
            File.AppendAllText(lab, " ");
            Denied(() => MateConfig.Recover(backup, probe, busy), "覆盖优化后的新设置");
            File.WriteAllText(lab, expected, new UTF8Encoding(true));
            MateConfig.Recover(backup, probe, busy);
            Assert(before.SequenceEqual(File.ReadAllBytes(lab)), "恢复没有逐字节还原");
            var corrupt = File.ReadAllBytes(backup);
            corrupt[corrupt.Length-1] ^= 1;
            File.WriteAllBytes(backup, corrupt);
            Denied(() => MateConfig.Recover(backup, probe, busy), "损坏的备份");
            string gifts = FileOf(dir, "messageStyleStore.json",
                "{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":true,\"showNormalGiftEffect\":false}}}");
            Assert(scan(gifts).Changes.Single().Id == "showGiftEffect", "礼物开关错误");
            File.WriteAllText(gifts + ".lock", "");
            Assert(!scan(gifts).CanWrite, "锁定文件应只读");
            File.Delete(gifts + ".lock");
            File.WriteAllText(Path.ChangeExtension(gifts,".lock"), "");
            Assert(!scan(gifts).CanWrite, "存储目录中的同名锁应阻止写入");
            string duplicate = FileOf(dir, "重复.json", "{\"mateLabStore\":{},\"mateLabStore\":{}}");
            Denied(() => scan(duplicate), "解析重复键");

            string source = FileOf(dir, "sourceStore.json",
                "{\"sourceStore\":{\"currentScene\":\"A\",\"sceneSource\":{\"A\":{\"data\":{"
                + "\"s\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"h\":{\"type\":\"game\",\"visible\":false,\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"w\":{\"type\":\"window\",\"payload\":{\"fpsLimit\":false,\"fps\":30}}}}}}}");
            string video = "\"newVideoEnc\":\"H264_NVENC_EX\",\"encoderCore\":\"gpu\",\"fps\":60,"
                + "\"bitrate\":6000,\"resolution\":[1920,1080],\"lookAhead\":true,\"psychoVisualTuning\":true";
            string mainJson = "{\"isVertical\":false,\"useDualHorizontal\":false,\"liveAtoms\":[]," + video + "}";
            string atomJson = "{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{" + video + "}}}}";
            string settings = FileOf(dir, "settings.json", mainJson);
            string atoms = FileOf(dir, "live-atom-settings.json", atomJson);
            Assert(!scan(source).CanWrite, "缺少参照帧率时不应写入");
            var games = MateConfig.Inspect(source, settings, probe, busy);
            string capture = games.Changes.Single().Id;
            File.AppendAllText(settings, " ");
            Denied(() => MateConfig.Apply(games, new[] { capture }), "关联设置变化");
            File.WriteAllText(settings, mainJson);
            backup = MateConfig.Apply(games, new[] { capture });
            string changed = File.ReadAllText(source);
            Assert(changed.Contains("\"fpsLimit\":true,\"fps\":60") && changed.Split(new[] { "\"fpsLimit\":false" },
                StringSplitOptions.None).Length == 3, "应只修改可见游戏源");
            MateConfig.Recover(backup, probe, busy);

            var enc = scan(settings);
            Assert(enc.Changes.Count == 2 && !enc.Changes.Any(i => i.Recommended), "编码应由用户独立选择");
            backup = MateConfig.Apply(enc, new[] { "lookAhead" });
            Assert(File.ReadAllText(settings) == mainJson.Replace("\"lookAhead\":true", "\"lookAhead\":false")
                && File.ReadAllText(atoms) == atomJson.Replace("\"lookAhead\":true", "\"lookAhead\":false"),
                "两份编码配置未同步");
            MateConfig.Recover(backup, probe, busy);
            Assert(File.ReadAllText(settings) == mainJson && File.ReadAllText(atoms) == atomJson, "成对还原错误");
            File.WriteAllText(atoms, atomJson.Replace("6000", "6500"));
            Assert(!scan(settings).CanWrite, "参数不一致时应跳过编码");
            File.WriteAllText(atoms, atomJson);
            int checks = 0;
            var raced = MateConfig.Inspect(settings, null, probe, () =>
            {
                if (++checks == 4) File.AppendAllText(atoms, " ");
                return false;
            });
            Denied(() => MateConfig.Apply(raced, new[] { "lookAhead" }), "第二份配置在替换前变化");
            Assert(File.ReadAllText(settings) == mainJson && File.ReadAllText(atoms) == atomJson + " ",
                "未回滚第一份配置或覆盖了新的第二份配置");
        }
    }
}
