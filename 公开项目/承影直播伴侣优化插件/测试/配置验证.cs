using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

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
            string wb = Directory.CreateDirectory(Path.Combine(dir, "WBStore")).FullName;
            string storage = Directory.CreateDirectory(Path.Combine(dir, "storage")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(dir, "另一份配置", "storage")).FullName;

            string text = "{\r\n \"mateLabStore\":{\"enableAISummary\":true, \"enableAiComment\":true,"
                + "\"enableVoiceTrigger\":false,\"gameHighlightEnabled\":true,\"gameHighlightBacktrackingEnabled\":1},"
                + "\"note\":\"\\u4e2d\", \"id\":9007199254740993, \"other\":{\"enableAISummary\":true}\r\n}";
            string lab = Path.Combine(wb, "mateLabStore.json");
            File.WriteAllText(lab, text, new UTF8Encoding(true));
            byte[] before = File.ReadAllBytes(lab);
            var plan = scan(lab);
            Assert(!MateConfig.Scan(lab, "").CanWrite, "未知版本应只读");
            Assert(plan.CanWrite && plan.Changes.Count == 3 && !plan.Changes.Any(i => i.Recommended), "可选功能清单错误");
            Assert(plan.WritablePaths.SequenceEqual(new[] { lab }), "未列明辅助选项的目标文件");
            Denied(() => scan(FileOf(other, "改名.json", text)), "误用任意 JSON 文件");
            Denied(() => scan(FileOf(other, "messageStyleStore.json", text)), "文件名与配置结构不符");
            Denied(() => scan(FileOf(other, "mateLabStore.json",
                "{\"mateLabStore\":{\"enableAISummary\":true},\"messageStyleStore\":{}}")), "单个配置文件混合根对象");
            Denied(() => scan(FileOf(other, "settings.json", "{\"fps\":60}")), "非伴侣的视频设置");
            var off = scan(FileOf(other, "mateLabStore.json","{\"mateLabStore\":{\"enableAISummary\":false}}"));
            Assert(!off.CanWrite && off.Notice.Contains("已关闭") && off.WritablePaths.Length == 0, "关闭状态识别错误");
            Denied(() => MateConfig.Apply(plan, new[] { "伪造字段" }), "伪造的选项");
            version = "13.6.2.0";
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "扫描后的版本变化");
            version = MateConfig.Supported;
            running = true;
            Assert(scan(lab).WritablePaths.Length == 0, "运行中不应有可写路径");
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "扫描后启动伴侣");
            running = false;
            var backup = MateConfig.Apply(plan, new[] { "enableAiComment" });
            var expected = text.Replace("\"enableAiComment\":true", "\"enableAiComment\":false");
            Assert(File.ReadAllText(lab) == expected && File.ReadAllBytes(lab)[0] == 239, "原文格式、长整数或 BOM 被改动");
            Denied(() => MateConfig.Apply(plan, new[] { "enableAiComment" }), "复用过期预览");
            Assert(MateConfig.PreviewRestore(backup,probe,busy).SequenceEqual(new[] {lab}), "还原前未列明目标文件");
            Denied(() => MateConfig.RestorePaths(backup, ""), "未连接伴侣预览还原");
            Denied(() => MateConfig.PreviewRestore(backup,probe,() => true), "伴侣运行时预览还原");
            string moved = Path.Combine(other, "移出备份.cybak");
            File.Copy(backup, moved);
            Denied(() => MateConfig.PreviewRestore(moved,probe,busy), "异地备份");
            File.WriteAllText(lab + ".lock", "");
            Denied(() => MateConfig.PreviewRestore(backup,probe,busy), "还原前文件被锁定");
            File.Delete(lab + ".lock");
            File.AppendAllText(lab, " ");
            Denied(() => MateConfig.PreviewRestore(backup,probe,busy), "预览冲突的备份");
            Denied(() => MateConfig.Recover(backup, probe, busy), "覆盖优化后的新设置");
            File.WriteAllText(lab, expected, new UTF8Encoding(true));
            MateConfig.Recover(backup, probe, busy);
            Assert(before.SequenceEqual(File.ReadAllBytes(lab)), "恢复没有逐字节还原");
            Denied(() => MateConfig.PreviewRestore(backup,probe,busy), "重复还原相同配置");
            var corrupt = File.ReadAllBytes(backup);
            corrupt[corrupt.Length-1] ^= 1;
            File.WriteAllBytes(backup, corrupt);
            Denied(() => MateConfig.Recover(backup, probe, busy), "损坏的备份");
            string gifts = FileOf(wb, "messageStyleStore.json",
                "{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":true,\"showNormalGiftEffect\":false}}}");
            Assert(scan(gifts).Changes.Single().Id == "showGiftEffect", "礼物开关错误");
            File.WriteAllText(gifts + ".lock", "");
            Assert(!scan(gifts).CanWrite, "锁定文件应只读");
            File.Delete(gifts + ".lock");
            File.WriteAllText(Path.ChangeExtension(gifts,".lock"), "");
            Assert(!scan(gifts).CanWrite, "存储目录中的同名锁应阻止写入");
            string duplicate = FileOf(other, "mateLabStore.json", "{\"mateLabStore\":{},\"mateLabStore\":{}}");
            Denied(() => scan(duplicate), "解析重复键");

            string source = FileOf(wb, "sourceStore.json",
                "{\"sourceStore\":{\"currentScene\":\"A\",\"sceneSource\":{\"A\":{\"data\":{"
                + "\"s\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"h\":{\"type\":\"game\",\"visible\":false,\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"m\":{\"type\":\"game\",\"payload\":{\"minigame\":{},\"fpsLimit\":false,\"fps\":30}},"
                + "\"l\":{\"type\":\"game\",\"lock\":true,\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"v\":{\"type\":\"game\",\"viewIndex\":1,\"payload\":{\"fpsLimit\":false,\"fps\":30}},"
                + "\"w\":{\"type\":\"window\",\"payload\":{\"fpsLimit\":false,\"fps\":30}}}}}}}");
            string video = "\"newVideoEnc\":\"H264_NVENC_EX\",\"encoderCore\":\"gpu\",\"fps\":60,"
                + "\"bitrate\":6000,\"resolution\":[1920,1080],\"lookAhead\":true,\"psychoVisualTuning\":true";
            string mainJson = "{\"isVertical\":false,\"useDualHorizontal\":false,\"liveAtoms\":[]," + video + "}";
            string atomJson = "{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{" + video + "}}}}";
            string settings = FileOf(storage, "settings.json", mainJson);
            string atoms = FileOf(storage, "live-atom-settings.json", atomJson);
            Assert(!scan(source).CanWrite, "缺少参照帧率时不应写入");
            var mixed = MateConfig.Inspect(source, FileOf(other, "settings.json", mainJson), probe, busy);
            Assert(!mixed.CanWrite && mixed.Files.Count == 1, "不可读取或使用其他账号的帧率");
            var games = MateConfig.Inspect(source, settings, probe, busy);
            Assert(games.WritablePaths.SequenceEqual(new[] {source}), "把仅用来参照的帧率文件列为写入对象");
            string capture = games.Changes.Single().Id;
            File.AppendAllText(settings, " ");
            Denied(() => MateConfig.Apply(games, new[] { capture }), "关联设置变化");
            File.WriteAllText(settings, mainJson);
            backup = MateConfig.Apply(games, new[] { capture });
            string changed = File.ReadAllText(source);
            Assert(changed.Contains("\"fpsLimit\":true,\"fps\":60") && changed.Split(new[] { "\"fpsLimit\":false" },
                StringSplitOptions.None).Length == 6, "应只修改可见且可调整的主画面游戏源");
            MateConfig.Recover(backup, probe, busy);

            var enc = scan(settings);
            Assert(enc.Changes.Count == 2 && !enc.Changes.Any(i => i.Recommended), "编码应由用户独立选择");
            Assert(enc.WritablePaths.SequenceEqual(new[] {settings, atoms}), "编码目标文件清单不符");
            backup = MateConfig.Apply(enc, new[] { "lookAhead" });
            Assert(MateConfig.PreviewRestore(backup,probe,busy).SequenceEqual(new[] {settings, atoms}), "编码双文件还原预检错误");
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
            RestoreChoices(dir);
        }

        static string Change(string key, string value, params string[] paths)
        {
            var p=MateConfig.NewPlan(()=>MateConfig.Supported,()=>false);
            p.Items.Add(new ConfigChange(key,"测试","合成快照","","",false));
            foreach(var path in paths)
            {
                var file=p.Read(path);
                file.Edit(key,file.Root["value"],value);
            }
            MateConfig.FinishPlan(p);
            return MateConfig.Apply(p,new[]{key});
        }

        static string OldBackup(string target)
        {
            string folder=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target),"承影备份")).FullName;
            string path=Path.Combine(folder,"伴侣配置_旧版_"+Path.GetFileNameWithoutExtension(target)+".cybak");
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            using(var sha=SHA256.Create())
            {
                writer.Write("承影配置备份1");
                writer.Write(MateConfig.Supported);
                writer.Write(1);
                writer.Write(target);
                writer.Write(sha.ComputeHash(File.ReadAllBytes(target)));
                byte[] original=Encoding.UTF8.GetBytes("{\"value\":0}");
                writer.Write(original.Length);
                writer.Write(original);
                writer.Flush();
                File.WriteAllBytes(path,ProtectedData.Protect(stream.ToArray(),null,DataProtectionScope.CurrentUser));
            }
            return path;
        }

        static void RestoreChoices(string directory)
        {
            Func<string> probe=()=>MateConfig.Supported;
            Func<bool> idle=()=>false;
            string root=Directory.CreateDirectory(Path.Combine(directory,"分类还原")).FullName;
            string wb=Directory.CreateDirectory(Path.Combine(root,"WBStore")).FullName;
            string storage=Directory.CreateDirectory(Path.Combine(root,"storage")).FullName;
            const string first="{\"value\":0}";
            string source=FileOf(wb,"sourceStore.json",first);
            string settings=FileOf(storage,"settings.json",first);
            string atom=FileOf(storage,"live-atom-settings.json",first);
            string scene=Change("scene","1",source);
            string video=Change("fps","2",settings,atom,source);
            string feature=Change("mini","3",source);
            string unrelated=Directory.CreateDirectory(Path.Combine(root,"其他目录","承影备份")).FullName;
            FileOf(unrelated,"伴侣配置_无关.cybak","ignored");
            var list=MateConfig.DiscoverBackups(root);
            var entries=list.Entries;
            Assert(list.Conflicts==0 && list.Unclassified==0 && entries.Count==3,"清单应仅读取账号内两个指定备份目录");
            Assert(entries.Select(e=>e.PathName).SequenceEqual(new[]{feature,video,scene}) &&
                entries.Select(e=>e.Category).SequenceEqual(new[]{"伴侣功能","直播画质","场景素材"}),"分类、跨目录或时间顺序错误");
            Denied(()=>MateConfig.RestoreGroups(entries,probe,()=>true,false),"伴侣运行时还原分类");
            Denied(()=>MateConfig.RestoreGroups(entries.Take(0),probe,idle,true),"未勾选类别时还原");
            Denied(()=>MateConfig.RestoreGroups(entries.Skip(2),probe,idle,true),"跨类别覆盖较新的设置");
            var targets=MateConfig.RestoreGroups(entries.AsEnumerable().Reverse(),probe,idle,false);
            Assert(targets.Length==3 && File.ReadAllText(source)=="{\"value\":3}","预检时误写配置");
            File.AppendAllText(settings," ");
            Denied(()=>MateConfig.RestoreGroups(entries,probe,idle,true),"预检后出现文件冲突");
            Assert(File.ReadAllText(source)=="{\"value\":3}" && MateConfig.DiscoverBackups(root).Conflicts>0,
                "发现冲突时仍然修改较新的设置");
            File.WriteAllText(settings,"{\"value\":2}");
            byte[] bytes=File.ReadAllBytes(feature);
            File.WriteAllBytes(feature,File.ReadAllBytes(scene));
            Denied(()=>MateConfig.RestoreGroups(entries,probe,idle,true),"备份在选中后被换掉");
            File.WriteAllBytes(feature,bytes);
            MateConfig.RestoreGroups(entries.AsEnumerable().Reverse(),probe,idle,true);
            Assert(targets.All(p=>File.ReadAllText(p)==first),"多类别没有逆序还原");
            var cleared=MateConfig.DiscoverBackups(root);
            Assert(cleared.Entries.Count==0 && cleared.Conflicts==0,"还原后仍误报历史冲突");
            string oldRoot=Directory.CreateDirectory(Path.Combine(directory,"旧版兼容")).FullName;
            string oldWb=Directory.CreateDirectory(Path.Combine(oldRoot,"WBStore")).FullName;
            var shared=FileOf(oldWb,"sourceStore.json","{\"value\":1}");
            var old=OldBackup(shared);
            OldBackup(FileOf(oldWb,"mateLabStore.json","{\"value\":1}"));
            var legacy=MateConfig.DiscoverBackups(oldRoot);
            Assert(legacy.Unclassified==1 && legacy.Entries.Single().Category==MateConfig.FeatureGroup,
                "旧版单独场景文件没有确切分类，不应自动还原");
            MateConfig.Recover(old,probe,idle);
            Assert(File.ReadAllText(shared)==first,"单份旧版备份还原失效");
        }
    }
}
