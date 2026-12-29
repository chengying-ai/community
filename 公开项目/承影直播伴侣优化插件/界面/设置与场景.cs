using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        const string JsonFilter="伴侣配置|*.json";
        ConfigPlan plan;
        readonly HashSet<string> selected=new HashSet<string>();
        SceneReport report;
        readonly HashSet<SceneFinding> remove=new HashSet<SceneFinding>();
        SceneFinding replace;
        string replacement, sceneName, backup;
        bool Confirm(string text)
        {
            return MessageBox.Show(this,text,NameText,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
        }
        const string AcceptedConfigs="伴侣设置|mateLabStore.json;messageStyleStore.json;sourceStore.json;settings.json";
        string referenceFile;
        Button applyButton;
        readonly WrapPanel configActions=new WrapPanel();
        readonly List<CheckBox> configSwitches=new List<CheckBox>();
        void ResetConfig()
        {
            plan=null; selected.Clear(); configSwitches.Clear();
            referenceFile=null; applyButton=null;
        }

        string FindConfig(string file)
        {
            string home=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var paths=new[]{"webcast_mate","直播伴侣","抖音直播伴侣"}
                .Select(n=>Path.Combine(home,n,file=="settings.json"?"storage":"WBStore",file))
                .Where(File.Exists).ToArray();
            if(paths.Length==1)return paths[0];
            var dialog=new OpenFileDialog {Title="选择 "+file,Filter="伴侣配置|"+file,FileName=file,
                InitialDirectory=paths.Length==0?home:Path.GetDirectoryName(paths[0])};
            if(dialog.ShowDialog(this)!=true)return null;
            if(!String.Equals(Path.GetFileName(dialog.FileName),file,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("此处需要选择 "+file+"。");
            return dialog.FileName;
        }
        void ScanConfig(){ ReadConfig(Pick("选择伴侣配置，只预览可调整的字段",AcceptedConfigs)); }
        void ReadConfig(string path)
        {
            if(String.IsNullOrEmpty(path))return;
            string settings=null;
            if(String.Equals(Path.GetFileName(path),"sourceStore.json",StringComparison.OrdinalIgnoreCase))
            {
                var account=Directory.GetParent(Path.GetDirectoryName(path));
                if(account!=null)
                {
                    var linked=Path.Combine(account.FullName,"storage","settings.json");
                    if(File.Exists(linked))settings=linked;
                }
            }
            ScanFile(path,settings);
        }
#if WITH_UI
        internal Func<string,string,ConfigPlan> previewReader;
#endif
        void ScanFile(string path,string settings)
        {
            ResetConfig();
            try
            {
#if WITH_UI
                if(testing && previewReader!=null)plan=previewReader(path,settings);
                else
#endif
                plan=MateConfig.Scan(path,runtime==null?"":launcher,settings);
                referenceFile=settings;
                if(plan.CanWrite)foreach(var item in plan.Changes.Where(i=>i.Recommended))selected.Add(item.Id);
            }
            finally {Navigate(1);scroll.ScrollToTop();}
        }
        void UpdateSelection()
        {
            if(applyButton==null)return;
            applyButton.Content=selected.Count==0?"备份并应用":"备份并应用 "+selected.Count+" 项";
            applyButton.IsEnabled=plan!=null && plan.CanWrite && selected.Count!=0;
        }
        void ClearSelection()
        {
            selected.Clear();
            foreach(var sw in configSwitches){sw.IsChecked=false;sw.Content="不改";}
            UpdateSelection();
        }
        void SetTopic(string title,string description,string action,string filename)
        {
            Row(title,description,Btn(action,()=>ReadConfig(FindConfig(filename))));
        }
        string ConfigTitle()
        {
            switch(Path.GetFileName(plan.FilePath).ToLowerInvariant())
            {
                case "matelabstore.json":return "AI 辅助和游戏高光";
                case "messagestylestore.json":return "主播侧礼物动画";
                case "sourcestore.json":return "游戏采集跟随直播帧率";
                default:return "NVENC 编码设置";
            }
        }
        static string QuickTitle(ConfigChange change)
        {
            switch(change.Id)
            {
                case "showGiftEffect":return "关闭全部礼物动画";
                case "showNormalGiftEffect":return "关闭普通礼物动画";
                case "showFlyMicGiftEffect":return "关闭连麦礼物动画";
                case "showFaceGiftEffect":return "关闭跟脸特效";
                case "lookAhead":return "关闭预先分析";
                case "psychoVisualTuning":return "关闭画面细节增强";
            }
            return change.Id.StartsWith("capture.")?change.Title:"关闭"+change.Title;
        }
        static string QuickHelp(ConfigChange change)
        {
            switch(change.Id)
            {
                case "showGiftEffect":return "只关你这边的动画，仍然能收礼。选这一项就够了。";
                case "showNormalGiftEffect":return "收到普通礼物时不再播放动画。";
                case "showFlyMicGiftEffect":return "连麦时不再播放飞麦礼物特效。";
                case "showFaceGiftEffect":return "不再显示跟随人脸移动的礼物特效。";
                case "enableAISummary":return "下播后不再自动生成总结。";
                case "enableAiComment":return "不再根据评论推荐回复。";
                case "enableVoiceTrigger":return "停止用语音控制伴侣，不会关掉麦克风。";
                case "gameHighlightEnabled":return "不再自动识别精彩时刻，已经录好的视频会保留。";
                case "gameHighlightBacktrackingEnabled":return "不再为高光保留前几秒的画面。";
                case "lookAhead":return "让显卡少分析几帧，画面变化快时可能少些细节。";
                case "psychoVisualTuning":return "减轻显卡负担，草木和衣服的纹理可能不如之前清晰。";
            }
            return change.Before+"  →  "+change.After;
        }
        void ConfigPage()
        {
            configSwitches.Clear();
            if(plan==null)
            {
                Heading("伴侣设置","只想关掉一两项功能，可以在这里快速检查。要重新打开它们，请到「伴侣功能」。");
                Row("按文件检查","如果下方没有找到设置，可以手动选择伴侣的配置文件。",Btn("选择文件",ScanConfig,true),5,true);
                SetTopic("AI 辅助和游戏高光","总结、回复、语音触发和高光回溯。","检查辅助","mateLabStore.json");
                SetTopic("主播侧礼物动画","查看普通、人脸和连麦礼物动效。","检查动效","messageStyleStore.json");
                SetTopic("游戏采集跟随直播帧率","只让直播伴侣按开播帧率采集，游戏帧率不变。","检查采集","sourceStore.json");
                SetTopic("显卡编码","检查能否减轻编码负担。更多选项在「直播画质」。","检查编码","settings.json");
                Help("点「检查」只会查看当前设置。选好后点「备份并应用」，重启伴侣生效。");
                return;
            }
            Heading(ConfigTitle(),plan.Changes.Count==0?"没有需要调整的项目。":"勾选想做的改动，再点「备份并应用」。其他设置保持原样。");
            var file=Label(Path.GetFileName(plan.FilePath)+"　·　"+new DirectoryInfo(Path.GetDirectoryName(plan.FilePath)).Name+"　（悬停查看完整路径）",13,false,muted);
            file.TextWrapping=TextWrapping.NoWrap;
            file.TextTrimming=TextTrimming.CharacterEllipsis;
            file.ToolTip=plan.FilePath;
            body.Children.Add(file);
            if(!String.IsNullOrEmpty(plan.Notice))Help(plan.Notice);
            if(plan.Changes.Any(c=>c.Category=="NVENC"))Help("关闭编码辅助分析可能减轻显卡负载，同时可能影响快速运动画面的细节。");
            foreach(var item in plan.Changes)
            {
                var turn=new CheckBox {Content=selected.Contains(item.Id)?"已选":"不改", IsChecked=selected.Contains(item.Id),IsEnabled=plan.CanWrite,
                    VerticalContentAlignment=VerticalAlignment.Center,MinHeight=44,MinWidth=76,Padding=new Thickness(7,0,0,0)};
                System.Windows.Automation.AutomationProperties.SetName(turn,QuickTitle(item));
                turn.Click+=(sender,e)=>{turn.Content=turn.IsChecked==true?"已选":"不改";if(turn.IsChecked==true)selected.Add(item.Id);else selected.Remove(item.Id);UpdateSelection();};
                configSwitches.Add(turn);
                Row(QuickTitle(item),QuickHelp(item),turn);
            }
            if(plan.CanWrite)
            {
                applyButton=Btn("备份并应用",ApplySettings,true);
                UpdateSelection();
                configActions.Children.Add(applyButton);
                configActions.Children.Add(Btn("清空勾选",ClearSelection));
                foreach(Button b in configActions.Children)b.Margin=new Thickness(0,10,10,5);
            }
        }
        void ApplySettings()
        {
            if(plan==null || !plan.CanWrite || selected.Count==0){Info("请先选择要调整的项目。");return;}
            string list=String.Join("\n",plan.Changes.Where(x=>selected.Contains(x.Id)).Select(x=>x.Title+"    "+x.Before+" → "+x.After));
            if(!Confirm("将备份并修改以下文件\n"+String.Join("\n",plan.WritablePaths)+"\n\n"+list))return;
            try {backup=lastBackup=MateConfig.Apply(plan,selected);}
            catch { Root(1);throw; }
            Root(4);Info("已备份并应用。请重新打开伴侣。");
        }

        void RestorePage()
        {
            Heading("备份与还原","暂停运行优化会撤销临时调度和自动收起。写入的配置需要从备份还原。");
            BackupChoices();
            var stop=Btn("停止并还原",()=>{if(active)Toggle();});
            stop.IsEnabled=active;
            Row("运行策略",active?"已开启":"已停止",stop,4,true);
            Row("伴侣设置备份",String.IsNullOrEmpty(backup)?"在原配置旁的「承影备份」目录选择 .cybak 文件。":backup,
                Btn("选择备份",()=>{
                    string path=Pick("选择原目录中的承影配置备份","承影配置备份|*.cybak");
                    if(path==null)return;backup=path;Navigate(4);
                }),5);
            Help("还原需要同一 Windows 用户、同一伴侣构建和原始文件位置。若检测到配置已被重新保存，插件会保留后续修改。");
            var undo=Btn("还原选中备份",()=>{
                if(CaptureBusy || pending.Count!=0){Info("还有未保存的修改，请先完成或取消等待。");return;}
                if(runtime==null){Info("请先连接直播伴侣安装目录。");return;}
                var targets=MateConfig.RestorePaths(backup,launcher);
                if(!Confirm("确定从以下备份还原配置？请先完全退出直播伴侣。\n\n"+backup+"\n\n将还原\n"+String.Join("\n",targets)))return;
                MateConfig.Restore(backup,launcher);
                if(lastBackup==backup)lastBackup=null;
                RefreshAfterRestore(targets);backup=null;Navigate(4);Info("已核对并还原备份内容。");
            },true);
            undo.IsEnabled=!String.IsNullOrEmpty(backup);
            var recent=Btn("本次最近备份",()=>{backup=lastBackup;Navigate(4);});
            recent.IsEnabled=!String.IsNullOrEmpty(lastBackup);
            Actions(undo,recent);
            Help("「场景检查」和「素材工坊」另存的副本不会被删除。");
        }
    }
}
