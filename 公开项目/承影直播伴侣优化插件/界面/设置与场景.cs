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
        // 仅在用户点对应的检查入口时查找公开版本所用的单个文件。
        // 多个目录同时存在时不替用户猜账号，仍请用户手动选择。
        string FindConfig(string file, string initialFolder=null)
        {
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string sub=file=="settings.json"?"storage":"WBStore";
            string[] roots={"webcast_mate","直播伴侣","抖音直播伴侣"};
            var paths=roots.Select(n=>Path.Combine(roaming,n,sub,file)).Where(File.Exists).ToArray();
            if(initialFolder!=null)
            {
                string candidate=Path.Combine(initialFolder,sub,file);
                if(File.Exists(candidate))return candidate;
            }
            else if(paths.Length==1)return paths[0];
            var dialog=new OpenFileDialog{Title="选择 "+file,Filter="直播伴侣配置|"+file+"|JSON 文件|*.json",FileName=file};
            if(paths.Length>0)dialog.InitialDirectory=Path.GetDirectoryName(paths[0]);
            else dialog.InitialDirectory=roaming;
            return dialog.ShowDialog(this)==true?dialog.FileName:null;
        }

        void ScanConfig() { ReadConfig(Pick("选择伴侣配置，只预览可调整的字段",JsonFilter)); }
        void ReadConfig(string path)
        {
            if(path==null)return;
            string settings=null;
            if(String.Equals(Path.GetFileName(path),"sourceStore.json",StringComparison.OrdinalIgnoreCase))
            {
                var account=Directory.GetParent(Path.GetDirectoryName(path));
                settings=FindConfig("settings.json",account==null?"":account.FullName);
                if(settings==null)return;
            }
            plan=null;
            selected.Clear();
            Navigate(1);
            plan=MateConfig.Scan(path,runtime==null?"":launcher,settings);
            foreach(var item in plan.Changes.Where(i=>i.Recommended))selected.Add(item.Id);
            Navigate(1);
        }
        void ConfigPage()
        {
            Heading("伴侣设置","先查看变更，完全退出直播伴侣后再应用。重启伴侣后生效。");
            Row(plan==null?"选择配置文件":Path.GetFileName(plan.FilePath),
                plan==null?"从 WBStore 或 storage 中选取一个 JSON 文件。":"已识别 "+plan.Changes.Count+" 项可调整内容。",
                Btn(plan==null?"选择文件":"重新扫描",ScanConfig,plan==null),5,true);
            if(plan==null)
            {
                Row("AI 辅助和游戏高光","总结、回复、语音触发和高光回溯。",Btn("检查辅助",()=>ReadConfig(FindConfig("mateLabStore.json"))));
                Row("主播侧礼物动画","查看普通、人脸和连麦礼物动效。",Btn("检查动效",()=>ReadConfig(FindConfig("messageStyleStore.json"))));
                Row("游戏采集跟随直播帧率","读取源配置和同一账号的 settings.json。",Btn("检查采集",()=>ReadConfig(FindConfig("sourceStore.json"))));
                Row("横屏单路 NVENC 编码","对照 settings.json 和 live-atom-settings.json。",Btn("检查编码",()=>ReadConfig(FindConfig("settings.json"))));
                Help("检查时只读取对应的本机配置。若未自动定位，请在伴侣的 WBStore 或 storage 中选择文件。未适配版本只读。");
                return;
            }
            Help(plan.FilePath);
            if(!String.IsNullOrEmpty(plan.Notice))Help(plan.Notice);
            if(plan.Changes.Any(c=>c.Category=="NVENC"))Help("关闭编码辅助分析可能减轻显卡负载，同时可能影响快速运动画面的细节。");
            foreach(var item in plan.Changes)
            {
                var turn=Switch(item.Title,selected.Contains(item.Id),b=>{if(b)selected.Add(item.Id);else selected.Remove(item.Id);});
                turn.IsEnabled=plan.CanWrite;
                Row(item.Title,item.Category+"　"+item.Before+"  →  "+item.After,turn);
            }
            var apply=Btn("备份并应用",ApplySettings,true);
            apply.IsEnabled=plan.CanWrite;
            Actions(apply,Btn("清除选择",()=>{plan=null;selected.Clear();Navigate(1);}));
        }

        void ApplySettings()
        {
            if(selected.Count==0){Info("请先选择要调整的项目。");return;}
            string list=String.Join("\n",plan.Changes.Where(x=>selected.Contains(x.Id)).Select(x=>x.Title+"    "+x.Before+" → "+x.After));
            if(!Confirm("将备份并修改 "+Path.GetFileName(plan.FilePath)+" 及必要的关联配置。\n\n"+list))return;
            backup=lastBackup=MateConfig.Apply(plan,selected);
            plan=null;selected.Clear();Navigate(4);Info("已完成配置备份和修改。请重新打开伴侣。");
        }

        void RestorePage()
        {
            Heading("备份与还原","停止运行优化只会撤销临时调度和自动收起。写入的配置要从备份还原。");
            Row("运行策略",active?"正在运行":"已停止",Btn("停止并还原",()=>{
                if(active)Toggle();
                Navigate(4);
                if(runtime!=null && last!=null && last.Minimized)Info("如需展开手动收起的窗口，请点击「运行优化」中的展开按钮。");
                else Info("运行策略已停止。");
            }),4,true);
            Row("伴侣设置备份",String.IsNullOrEmpty(backup)?"在原配置旁的「承影备份」目录选择 .cybak 文件。":backup,
                Btn("选择备份",()=>{
                    string path=Pick("选择原目录中的承影配置备份","承影配置备份|*.cybak");
                    if(path==null)return; backup=path;Navigate(4);
                }),5);
            Help("还原需要同一 Windows 用户、同一伴侣构建和原始文件位置。若检测到配置已被重新保存，插件会保留后续修改。");
            var undo=Btn("还原选中备份",()=>{
                if(runtime==null){Info("请先连接直播伴侣安装目录。");return;}
                if(!Confirm("确定从以下备份还原配置？请先完全退出直播伴侣。\n\n"+backup))return;
                MateConfig.Restore(backup,launcher);
                plan=null; selected.Clear();backup=null; Navigate(4);Info("已核对并还原备份内容。");
            },true);
            undo.IsEnabled=!String.IsNullOrEmpty(backup);
            Actions(undo,Btn("本次最近备份",()=>{backup=lastBackup;Navigate(4);if(backup==null)Info("本次还没有应用过设置。");}));
            Help("场景检查和素材工坊只生成副本，保留的原文件可以继续使用。");
        }

        void ScenePage()
        {
            Heading("场景检查","查找隐藏素材、重复采集和静音循环视频。所有修改只写进新副本。");
            Row(report==null?"选择场景文件":sceneName,report==null?"请选择 WBStore 目录里的 sourceStore.json。":report.Summary,
                Btn("选择场景",()=>{
                    string p=Pick("选择场景 JSON 文件",JsonFilter);
                    if(p==null)return;
                    report=SceneInspector.Inspect(p);sceneName=Path.GetFileName(p);
                    remove.Clear();replace=null;replacement=null;Navigate(2);
                },true),5,true);
            if(report==null)
            {
                Row("检查素材用途","隐藏的视频可能还在播放声音。关联到其他画布、分组和快捷键的项目会保留。");
                Row("替换轻量副本","先在素材工坊制作同类副本，再为检查结果中的素材选择替换文件。");
                Row("生成场景副本","使用新文件名保存 JSON，不直接写入直播伴侣。");
                Actions(Btn("打开素材工坊",()=>Navigate(3)));
                return;
            }
            foreach(var finding in report.Findings)
            {
                var options=new StackPanel();
                if(finding.CanRemove)options.Children.Add(Btn(remove.Contains(finding)?"取消移除":"标记移除",()=>{
                    if(!remove.Add(finding))remove.Remove(finding);
                    if(replace==finding){replace=null;replacement=null;}
                    Navigate(2);
                }));
                if(finding.CanReplace)options.Children.Add(Btn(replace==finding?"取消替换":"替换副本",()=>{
                    if(replace==finding){replace=null;replacement=null;}
                    else
                    {
                        var p=Pick("替换为同类素材，每个副本可替换一项","本机素材|*.mp4;*.mov;*.png");
                        if(p==null)return;replace=finding;replacement=p;remove.Remove(finding);
                    }
                    Navigate(2);
                }));
                Row(finding.Label,remove.Contains(finding)?"将在副本中移除":replace==finding?"将替换为 "+Path.GetFileName(replacement):
                    options.Children.Count==0?"仅供查看，保持原样。":"保留原素材",options);
            }
            Actions(Btn("另存场景副本",SaveScene,true),Btn("打开素材工坊",()=>Navigate(3)));
        }
        void SaveScene()
        {
            if(remove.Count==0 && replace==null){ Info("还没有选择可移除或替换的素材。");return; }
            var dialog=new SaveFileDialog {Title="仅另存新文件",FileName="承影场景副本.json",Filter=JsonFilter,DefaultExt=".json"};
            if(dialog.ShowDialog(this)!=true)return;
            Info(SceneInspector.SaveCopy(report,dialog.FileName,remove,replace,replacement));
        }
    }
}
