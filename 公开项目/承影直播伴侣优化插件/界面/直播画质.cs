using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        const string QualitySection = "直播画质";
        const string QualityPreference = "允许降低画质";
        QualitySnapshot quality;
        QualityValues qualityDraft;
        string qualityLauncher, qualityPath, qualityError, qualityBackup;
        bool qualityChecked;
        Button qualityApply;
        bool QualityProtected { get { return !Enabled(QualityPreference); } }

        void ResetQuality()
        {
            quality = null;
            qualityDraft = null;
            qualityChecked = false;
            qualityPath = null;
            qualityError = null;
            qualityApply = null;
            qualityBackup = null;
        }

        void ReadQuality(string path)
        {
            if (qualityLauncher!=launcher || !String.Equals(qualityPath,path,StringComparison.OrdinalIgnoreCase))
                qualityBackup=null;
            quality = null;
            qualityDraft = null;
            qualityChecked = true;
            qualityLauncher = launcher;
            qualityError = null;
            qualityPath = path;
            try
            {
                if (String.IsNullOrEmpty(qualityPath) && !testing) qualityPath = MateFolder(@"storage\settings.json");
                if (String.IsNullOrEmpty(qualityPath))
                {
                    qualityError = "没找到伴侣画质设置，请打开伴侣保存一次视频设置，或手动选择 storage 中的 settings.json。";
                    return;
                }
                quality = QualityManager.Scan(qualityPath,runtime==null ? "" : launcher);
                qualityDraft = quality.Original.Copy();
            }
            catch (Exception ex) { qualityError = "读取画质失败。"+ex.Message; }
        }

        // 首页和直播详情共用这份快照，避免每次性能采样都重新解析配置。
        string QualitySummary()
        {
            if (!qualityChecked || qualityLauncher != launcher) ReadQuality(null);
            if (quality == null) return "尚未读取画质";
            return quality.Resolution+"　"+quality.Original.Fps+" 帧　"+quality.Bitrate+" kbps　"+quality.Codec;
        }

        bool QualityPending()
        {
            return quality != null && qualityDraft != null && !quality.Original.Same(qualityDraft);
        }

        void RefreshQuality(bool choose)
        {
            if (QualityPending() && !Confirm("刷新设置会放弃本页还没应用的选择。继续吗？")) return;
            string path = choose ? Pick("选择伴侣的视频设置", "伴侣视频设置|settings.json") : qualityPath;
            if (choose && path == null) return;
            ReadQuality(path);
            Navigate(11);
        }

        void UpdateQualityApply()
        {
            if (qualityApply == null) return;
            qualityApply.IsEnabled = QualityPending() && !Waiting(QualitySection) && (quality.Editable || quality.CanQueue);
        }

        ComboBox QualityChoice(string label,string[] labels,int currentIndex,bool editable,Action<int> set,int blocked=-1)
        {
            var c=new ComboBox {Width=128,Height=36,FontSize=14,IsEnabled=editable,
                VerticalContentAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(c,label);
            for (int i=0;i<labels.Length;i++)
                c.Items.Add(new ComboBoxItem {Content=labels[i],IsEnabled=i!=blocked || i==currentIndex});
            c.SelectedIndex=currentIndex;
            c.SelectionChanged+=(sender,args)=>{
                if (c.SelectedIndex<0) return;
                set(c.SelectedIndex);
                UpdateQualityApply();
            };
            return c;
        }

        void QualityPage()
        {
            string summary=QualitySummary();
            bool waiting=Waiting(QualitySection);
            Heading("直播画质","这里显示伴侣保存的设置，开播时的实际码率还会受网络影响。");
            var protect=Switch("画质保护",QualityProtected,on=>{
                options[QualityPreference]=!on;
                if (on && qualityDraft!=null)
                {
                    if (qualityDraft.Fps==30) qualityDraft.Fps=quality.Original.Fps;
                    if (qualityDraft.Preset=="p1") qualityDraft.Preset=quality.Original.Preset;
                }
                SaveOptions();
                Navigate(11);
            });
            protect.IsEnabled=!waiting;
            Row("当前画质",summary,null,4,true);
            Row("画质保护",QualityProtected?"要选「极速」或 30 帧，请先关掉保护。":"可选全部支持的档位。",protect);
            if (!String.IsNullOrEmpty(qualityError)) Help(qualityError);
            if (waiting)
            {
                Row("等待退出伴侣","伴侣完全退出 12 秒后，核对配置再保存。",Btn("取消等待",()=>CancelWait(QualitySection)));
            }
            else Actions(Btn("刷新设置",()=>RefreshQuality(false)),Btn("选择文件",()=>RefreshQuality(true)),
                Btn("还原伴侣设置",RestoreQuality));

            bool available=quality!=null && (quality.Editable || quality.CanQueue);
            bool allowed=available && !waiting;
            if (quality!=null)
            {
                var origin=Label(quality.Files.FilePath,13,false,muted);
                origin.TextTrimming=TextTrimming.CharacterEllipsis;
                origin.TextWrapping=TextWrapping.NoWrap;
                origin.ToolTip=quality.Files.FilePath;
                body.Children.Add(origin);
                if (!String.IsNullOrEmpty(quality.Notice)) Help(quality.Notice);
            }
            if (!available)
            {
                foreach (var x in new[]{
                    new[]{"编码偏好","选「轻量」省显卡，选「画质」留更多细节。"},
                    new[]{"直播帧率","60 帧看动作更流畅，30 帧更省资源。"},
                    new[]{"视频码率","固定码率让上传速度更稳定，可变码率会跟随画面变化。"},
                    new[]{"预先分析","提前分析接下来的画面，关掉能减轻显卡负担。"},
                    new[]{"保留画面细节","让草地、头发等细节更清楚，会多用一点显卡。"},
                    new[]{"连续 B 帧","1 帧延迟较低，2 帧压缩得更紧。"}})
                    Row(x[0],x[1],Label(quality==null?"未读到设置":"暂不支持",13,false,muted));
                qualityApply=Btn("应用",ApplyQuality,true);
                qualityApply.IsEnabled=false;
                Actions(qualityApply);
                return;
            }
            var d=qualityDraft;
            var presets=new[]{"p1","p2","p3","p4"};
            if (!presets.Contains(quality.Original.Preset)) presets=presets.Concat(new[]{quality.Original.Preset}).ToArray();
            string[] names=presets.Select(p=>p=="p1" || p=="p2" || p=="p3" || p=="p4"
                ? QualityManager.Preference(p)+"  "+p.ToUpperInvariant() : "保留 "+p.ToUpperInvariant()).ToArray();
            Row("编码偏好","越偏向画质，显卡需要做的工作越多。",
                QualityChoice("编码偏好",names,Array.IndexOf(presets,d.Preset),allowed,i=>d.Preset=presets[i],QualityProtected?0:-1));
            if (quality.CanChangeFps)
                Row("直播帧率","60 帧更流畅，30 帧更省资源。改帧率时会核对当前场景的游戏采集。",
                    QualityChoice("直播帧率",new[]{"60 帧","30 帧"},d.Fps==60?0:1,allowed,i=>d.Fps=i==0?60:30,QualityProtected?1:-1));
            else Row("直播帧率","当前为 "+d.Fps+" 帧，保留原设置。");
            Row("视频码率","只切换固定或可变，保留目标值 "+quality.Bitrate+" kbps。网络拥堵时仍可能掉码率。",
                QualityChoice("视频码率",new[]{"固定  CBR","可变  VBR"},d.Rate=="CBR"?0:1,allowed,i=>d.Rate=i==0?"CBR":"VBR"));
            var analysis=Switch("预先分析",d.LookAhead,b=>{d.LookAhead=b;UpdateQualityApply();});
            analysis.IsEnabled=allowed;
            Row("预先分析","提前看几帧来安排编码，关掉可减轻显卡负担。",analysis);
            var detail=Switch("保留画面细节",d.Details,b=>{d.Details=b;UpdateQualityApply();});
            detail.IsEnabled=allowed;
            Row("保留画面细节","草木、衣服纹理更清楚，显卡也会多做一些工作。",detail);
            if (quality.CanChangeB)
            {
                int original=quality.Original.BFrames;
                var frames=original==1 || original==2 ? new[]{1,2} : new[]{1,2,original};
                Row("连续 B 帧","1 帧等待较短，2 帧通常能压得更紧。",
                    QualityChoice("连续 B 帧",frames.Select(v=>v==1||v==2?v+" 帧":"保留 "+v+" 帧").ToArray(),
                        Array.IndexOf(frames,d.BFrames),allowed,i=>d.BFrames=frames[i]));
            }
            else Row("连续 B 帧","当前设置没有确认支持 B 帧，保留原值。");
            qualityApply=Btn("应用",ApplyQuality,true);
            UpdateQualityApply();
            Actions(qualityApply);
        }

        void ApplyQuality()
        {
            if (Waiting(QualitySection)) { Info("已在等待伴侣退出。"); return; }
            if (!QualityPending()) { Info("画质没有变化。"); return; }
            if (qualityLauncher!=launcher || runtime==null) throw new InvalidOperationException("请连接伴侣并刷新画质。");
            var change=QualityManager.Prepare(quality,qualityDraft,QualityProtected,true);
            var paths=change.Files.Where(f=>f.Edits.Count>0).Select(f=>f.PathName).ToArray();
            var list=String.Join("\n",change.Changes.Select(i=>i.Title+"　"+i.Before+" → "+i.After));
            bool wait=MateBusy() || !change.CanWrite;
            string when=wait?"完全退出伴侣 12 秒后核对并备份，再应用以下改动。":"将先备份，再应用以下改动。";
            if (!Confirm(when+"\n\n"+list+"\n\n"+String.Join("\n",paths))) return;
            string originalLauncher=launcher;
            Action save=()=>{
                if (launcher!=originalLauncher || runtime==null) throw new InvalidOperationException("伴侣连接已变动，请重新检查画质。");
                change.Notice="";
                MateConfig.FinishPlan(change);
                if(!change.CanWrite) throw new InvalidOperationException(change.Notice);
                qualityBackup=backup=lastBackup=MateConfig.Apply(change,change.Changes.Select(i=>i.Id));
                ReadQuality(change.FilePath);
                if(current==11) Navigate(11);
                Info("已备份并应用画质设置，重开伴侣后生效。");
            };
            if (wait)
            {
                Defer(QualitySection,save,()=>{if(current==11) Navigate(11);},
                    WaitingIntent.Quality(quality.Original, qualityDraft, change));
                Navigate(11);
            }
            else save();
        }

        void RestoreQuality()
        {
            if (runtime==null) { Info("请先连接直播伴侣。");return; }
            if (MateBusy()) { Info("请完全退出伴侣后再还原画质。");return; }
            string path=qualityBackup;
            if (String.IsNullOrEmpty(path) || !File.Exists(path))
                path=Pick("选择画质备份","承影配置备份|*.cybak");
            if (String.IsNullOrEmpty(path)) return;
            var targets=MateConfig.RestorePaths(path,launcher);
            if (!targets.Any(p=>String.Equals(Path.GetFileName(p),"settings.json",StringComparison.OrdinalIgnoreCase)
                || String.Equals(Path.GetFileName(p),"live-atom-settings.json",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("这份备份没有待还原的画质设置，其他设置请从「还原」页处理。");
            if (!Confirm("将还原这份备份，放弃本页还没应用的选择。\n"+path+"\n\n将写回\n"+String.Join("\n",targets))) return;
            MateConfig.Restore(path,launcher);
            if (backup==path) backup=null;
            if (lastBackup==path) lastBackup=null;
            qualityBackup=null;
            ReadQuality(Path.Combine(Directory.GetParent(Path.GetDirectoryName(path)).FullName,"settings.json"));
            Navigate(11); Info("已还原画质。");
        }
    }
}
