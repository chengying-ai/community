using System;
using System.IO;
using System.Linq;
using System.Text;
#if WITH_UI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        internal void VerifyQualityControls(QualitySnapshot snapshot)
        {
            if (!testing) throw new InvalidOperationException("请使用离线验证窗口。");
            quality=snapshot;
            qualityChecked=true;
            qualityLauncher=launcher;
            qualityError=null;
            qualityPath=snapshot.Files.FilePath;
            qualityDraft=snapshot.Original.Copy();
            options.Remove(QualityPreference);
            Navigate(11);
            Func<string,FrameworkElement> find=label=>body.Children.OfType<Border>()
                .Select(b=>b.Child).OfType<DockPanel>().SelectMany(p=>p.Children.OfType<FrameworkElement>())
                .Single(e=>AutomationProperties.GetName(e)==label);
            Func<string,ComboBox> choice=label=>(ComboBox)find(label);
            Action<string,bool> toggle=(name,v)=>{
                var sw=(CheckBox)find(name);
                if (!sw.IsEnabled) throw new Exception(name+" 开关不可用。");
                sw.IsChecked=v;
                sw.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            };
            if (!QualitySummary().Contains("20000 kbps") || !QualityProtected || qualityApply.IsEnabled ||
                ((ComboBoxItem)choice("编码偏好").Items[0]).IsEnabled || ((ComboBoxItem)choice("直播帧率").Items[1]).IsEnabled)
                throw new Exception("当前画质或默认保护不正确。");
            toggle("画质保护",false);
            if (!((ComboBoxItem)choice("编码偏好").Items[0]).IsEnabled || !((ComboBoxItem)choice("直播帧率").Items[1]).IsEnabled)
                throw new Exception("关闭保护后没有开放极速和 30 帧。");
            choice("编码偏好").SelectedIndex=0;
            choice("直播帧率").SelectedIndex=1;
            choice("视频码率").SelectedIndex=0;
            toggle("预先分析",false);
            toggle("保留画面细节",true);
            choice("连续 B 帧").SelectedIndex=0;
            if (!qualityApply.IsEnabled || qualityDraft.Preset!="p1" || qualityDraft.Fps!=30 || qualityDraft.Rate!="CBR"
                || qualityDraft.LookAhead || !qualityDraft.Details || qualityDraft.BFrames!=1)
                throw new Exception("画质页面选择没有传到待应用设置。");
            toggle("画质保护",true);
            if (qualityDraft.Preset!="p3" || qualityDraft.Fps!=60 || qualityDraft.BFrames!=1 || qualityDraft.Rate!="CBR")
                throw new Exception("重开保护应只撤回极速与 30 帧。");
        }
    }
}
#endif

namespace Chengying.Tests
{
    public static class QualityTests
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("画质验证失败，" + message);
        }
        private static void Denied(Action action, string what)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            catch (IOException) { return; }
            catch (InvalidDataException) { return; }
            throw new Exception("画质验证失败，应拦截" + what);
        }
        private static void Write(string path,string text)
        {
            File.WriteAllText(path,text,new UTF8Encoding(false));
        }
        public static void Run(string tempRoot)
        {
            string root = Path.Combine(tempRoot,"模拟画质_" + Guid.NewGuid().ToString("N"));
            string storage = Directory.CreateDirectory(Path.Combine(root,"storage")).FullName;
            string wb = Directory.CreateDirectory(Path.Combine(root,"WBStore")).FullName;
            string main = Path.Combine(storage,"settings.json");
            string atom = Path.Combine(storage,"live-atom-settings.json");
            string source = Path.Combine(wb,"sourceStore.json");
            string fields = "\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":20000,\"newVideoEnc\":\"HEVC_NVENC_EX\","
                + "\"encoderCore\":\"gpu\",\"preset\":\"p3\",\"rateControl\":\"VBR\",\"lookAhead\":true,"
                + "\"psychoVisualTuning\":false,\"Bframes\":2,\"useBFrame\":true,\"support265BFrame\":true";
            string settings = "{\"isVertical\":false,\"useDualHorizontal\":false,\"liveAtoms\":[],\"unrelated\":123456789012345678," + fields + "}";
            string mirror = "{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{" + fields + "}}}}";
            string game = "{\"sourceStore\":{\"currentScene\":\"a\",\"sceneSource\":{\"a\":{\"data\":{"
                + "\"x\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":true,\"fps\":60}},"
                + "\"y\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":false,\"fps\":60}},"
                + "\"z\":{\"type\":\"game\",\"lock\":true,\"payload\":{\"fpsLimit\":true,\"fps\":60}}}}}}}";
            Write(main,settings); Write(atom,mirror); Write(source,game);
            Func<string> probe = () => MateConfig.Supported;
            Func<bool> busy = () => false;
            Func<QualitySnapshot> scan = () => QualityManager.Scan(main,MateConfig.NewPlan(probe,busy));
            var s = scan();
            Check(s.Editable && s.Resolution == "1920 × 1080" && s.Codec == "HEVC"
                && s.Bitrate == 20000 && s.CanChangeB && s.Original.Fps == 60, "当前画质识别不完整");
#if WITH_UI
            var desk=new ControlDesk(true);
            try { desk.VerifyQualityControls(s); }
            finally { desk.Close(); }
#endif
            Check(!QualityManager.Scan(main,MateConfig.NewPlan(probe,()=>true)).Editable, "伴侣运行期间必须只读");
            bool active=true;
            var waiting=QualityManager.Scan(main,MateConfig.NewPlan(probe,()=>active));
            var queued=waiting.Original.Copy();
            queued.Details=true;
            var later=QualityManager.Prepare(waiting,queued,true,true);
            Check(waiting.CanQueue && !later.CanWrite,"等待伴侣退出时出现可写状态");
            Denied(()=>MateConfig.Apply(later,new[]{"psychoVisualTuning"}),"在等待期间提前写入");
            active=false;
            MateConfig.FinishPlan(later);
            Check(later.CanWrite,"退出后未重新核对画质");
            Write(atom,mirror+" ");
            Denied(()=>MateConfig.Apply(later,new[]{"psychoVisualTuning"}),"等待期间主画面已更改");
            Write(atom,mirror);
            var draft = s.Original.Copy();
            draft.Preset = "p1";
            Denied(() => QualityManager.Prepare(s,draft,true),"保护开启时切到极速");
            draft.Preset = "p2";
            draft.Fps = 30;
            Denied(() => QualityManager.Prepare(s,draft,true),"保护开启时降帧");
            draft.Rate = "CBR"; draft.BFrames = 1; draft.Details = true; draft.LookAhead = false;
            var plan = QualityManager.Prepare(s,draft,false);
            Check(plan.WritablePaths.SequenceEqual(new[]{main,atom,source}) && plan.Changes.Count==7,
                "六项画质和跟随采集未同时列入预览");
            string backup = MateConfig.Apply(plan,plan.Changes.Select(c=>c.Id));
            string after = fields.Replace("\"p3\"","\"p2\"").Replace("\"VBR\"","\"CBR\"").Replace("\"fps\":60","\"fps\":30")
                .Replace("\"lookAhead\":true","\"lookAhead\":false").Replace("\"psychoVisualTuning\":false","\"psychoVisualTuning\":true")
                .Replace("\"Bframes\":2","\"Bframes\":1");
            Check(File.ReadAllText(main)==settings.Replace(fields,after) && File.ReadAllText(atom)==mirror.Replace(fields,after),
                "两份预设没有同步，或改动了未选择的码率、长整数等内容");
            Check(File.ReadAllText(source)==game.Replace("\"x\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":true,\"fps\":60",
                "\"x\":{\"type\":\"game\",\"payload\":{\"fpsLimit\":true,\"fps\":30"),"跟随采集误改");
            Check(MateConfig.PreviewRestore(backup,probe,busy).SequenceEqual(plan.WritablePaths),"画质恢复预检路径不一致");
            var updated = File.ReadAllText(source);
            Write(source,updated+" ");
            Denied(() => MateConfig.Recover(backup,probe,busy),"覆盖后续场景");
            Check(File.ReadAllText(main)==settings.Replace(fields,after),"冲突时发生部分恢复");
            Write(source,updated);
            MateConfig.Recover(backup,probe,busy);
            Check(File.ReadAllText(main)==settings && File.ReadAllText(atom)==mirror && File.ReadAllText(source)==game,
                "还原后原文不一致");
            Write(atom,mirror.Replace("20000","15000"));
            Check(!scan().Editable,"不一致的码率仍允许写入");
            Denied(() => QualityManager.Prepare(s,draft,false),"扫描后主画面变化");
            Write(atom,mirror.Replace("\"support265BFrame\":true","\"support265BFrame\":false"));
            Write(main,settings.Replace("\"support265BFrame\":true","\"support265BFrame\":false"));
            var limited=scan();
            Check(limited.Editable && !limited.CanChangeB,"HEVC 支持标记未生效");
            Denied(() => QualityManager.Prepare(limited,draft,false),"硬件未开放 B 帧");
            Write(atom,mirror.Replace("\"fps\":60","\"fps\":50"));
            Write(main,settings.Replace("\"fps\":60","\"fps\":50"));
            var fifty=scan();
            Check(fifty.Editable && !fifty.CanChangeFps,"非标准帧率应保留");
            Denied(()=>QualityManager.Prepare(fifty,draft,false),"覆盖非标准直播帧率");
            Write(main,settings.Replace("\"isVertical\":false","\"isVertical\":true"));
            Check(!scan().Editable,"允许写入竖屏");
            Write(main,settings); Write(atom,"{}");
            s = scan();
            draft = s.Original.Copy();
            draft.Preset = "p4";
            plan = QualityManager.Prepare(s,draft,true);
            Check(plan.WritablePaths.SequenceEqual(new[]{main}),"旧版空画布配置被列为写入对象");
            backup = MateConfig.Apply(plan,plan.Changes.Select(c=>c.Id));
            Check(File.ReadAllText(atom)=="{}" && File.ReadAllText(main)==settings.Replace("\"p3\"","\"p4\""),
                "单路配置写入不符合预期");
            MateConfig.Recover(backup,probe,busy);
            // 伴侣功能页的不同种类配置共用同一笔备份，避免恢复时漏掉一项。
            var batch = MateConfig.NewPlan(probe,busy);
            foreach (string filename in new[]{"mateLabStore","messageStyleStore","sourceStore","effectConfigStore",
                "groupLiveStore","guildBattleStore","interactPluginsStore"})
            {
                string path=Path.Combine(wb,filename+".json");
                Write(path,"{\"示例\":true}");
                var f=batch.Read(path);
                f.Edit("batch",f.Root["示例"],"false");
            }
            batch.Items.Add(new ConfigChange("batch","测试","模拟选择","开","关",true));
            MateConfig.FinishPlan(batch);
            backup=MateConfig.Apply(batch,new[]{"batch"});
            Check(MateConfig.PreviewRestore(backup,probe,busy).Length==7,"未覆盖七份伴侣功能文件");
            MateConfig.Recover(backup,probe,busy);
            Check(batch.Files.All(f=>File.ReadAllText(f.PathName)==f.Text),"功能组批量还原遗漏");
        }
    }
}
