using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        // 仅检查伴侣当前数据目录。多份数据无法判定当前身份时，保留手动选择入口。
        string BackupRoot()
        {
            if (testing) return null;
            string home=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (String.IsNullOrEmpty(home)) return null;
            var candidates=new[]{"webcast_mate","直播伴侣","抖音直播伴侣"}
                .Select(name=>Path.Combine(home,name))
                .Where(dir=>Directory.Exists(Path.Combine(dir,"WBStore")) ||
                    Directory.Exists(Path.Combine(dir,"storage"))).ToArray();
            return candidates.Length==1 ? candidates[0] : null;
        }

        void BackupChoices()
        {
            var holder=new StackPanel {Margin=new Thickness(0,8,0,13)};
            body.Children.Add(holder);
            holder.Children.Add(Label("还原伴侣设置",18,true));
            var note=Label("正在核对本机备份…",14,false,muted);
            note.Margin=new Thickness(0,6,0,9);
            holder.Children.Add(note);
            var groups=new WrapPanel();
            holder.Children.Add(groups);
            var refresh=Btn("刷新备份",()=>Navigate(4));
            var chosen=new List<MateConfig.BackupEntry>();
            var restore=Btn("确认还原",()=>RestoreChoices(chosen),true);
            restore.IsEnabled=false;
            refresh.Margin=new Thickness(9,0,0,0);
            var buttons=new WrapPanel {Margin=new Thickness(0,8,0,0)};
            buttons.Children.Add(restore);
            buttons.Children.Add(refresh);
            holder.Children.Add(buttons);
            string root=BackupRoot();
            if (root==null)
            {
                note.Text="没有找到唯一的伴侣数据目录。可在下方选择单份备份。";
                foreach(var title in new[]{MateConfig.SceneGroup,MateConfig.QualityGroup,MateConfig.FeatureGroup})
                    groups.Children.Add(new CheckBox {Content=title,IsEnabled=false,IsChecked=false,MinHeight=36,
                        VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0)});
                return;
            }
            refresh.IsEnabled=false;
            LoadChoices(root,holder,groups,note,chosen,restore,refresh);
        }

        async void LoadChoices(string root, StackPanel holder, WrapPanel groups, TextBlock note,
            List<MateConfig.BackupEntry> chosen, Button restore, Button refresh)
        {
            try
            {
                var list=await Task.Run(()=>MateConfig.DiscoverBackups(root));
                if (current!=4 || !body.Children.Contains(holder)) return;
                note.Text=list.Entries.Count==0 ? "没有可以自动还原的备份。" :
                    "选中要撤销的类别。每类从最近一次往前还原，遇到冲突就停止。";
                if (list.Conflicts>0) note.Text+=" 有 "+list.Conflicts+" 份记录被占用或与当前设置不符，已停止回溯相关文件。";
                if (list.Unclassified>0) note.Text+=" 有 "+list.Unclassified+" 份备份无法确认来源，已跳过。";
                note.ToolTip=root;
                foreach (var group in new[]{MateConfig.SceneGroup,MateConfig.QualityGroup,MateConfig.FeatureGroup})
                {
                    var items=list.Entries.Where(e=>e.Category==group).ToList();
                    var box=new CheckBox {Content=group+"（"+items.Count+"）",IsChecked=false,IsEnabled=items.Count>0,
                        FontSize=15,MinHeight=36,VerticalContentAlignment=VerticalAlignment.Center,
                        Margin=new Thickness(0,0,14,0),Padding=new Thickness(5,0,0,0)};
                    if (items.Count>0) box.ToolTip="最近一次　"+items[0].Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                    box.Click+=(sender,args)=>{
                        chosen.RemoveAll(e=>e.Category==group);
                        if (box.IsChecked==true) chosen.AddRange(items);
                        restore.IsEnabled=chosen.Count>0;
                        restore.Content=chosen.Count==0 ? "确认还原" : "确认还原 "+chosen.Count+" 次";
                    };
                    groups.Children.Add(box);
                }
            }
            catch (Exception e) { note.Text="本机备份检查失败。"+e.Message; }
            finally { refresh.IsEnabled=true; }
        }

        void RestoreChoices(List<MateConfig.BackupEntry> chosen)
        {
            if (chosen.Count==0) {Info("请先选择还原范围。");return;}
            if (runtime==null) {Info("请先连接直播伴侣。");return;}
            if (CaptureBusy || pending.Count!=0) {Info("还有待保存的设置，请先完成或取消等待。");return;}
            string root=BackupRoot();
            if (root==null || chosen.Any(e=>!String.Equals(new FileInfo(e.PathName).Directory.Parent.Parent.FullName,
                root,StringComparison.OrdinalIgnoreCase))) throw new IOException("当前伴侣目录有变化，请刷新备份。");
            var paths=MateConfig.RestoreGroups(chosen,launcher,false);
            string names=String.Join("、",chosen.Select(e=>e.Category).Distinct());
            if (!Confirm("还原「"+names+"」的 "+chosen.Count+" 次修改？\n\n将从最近一次依次往前还原。"
                +"受影响页面尚未应用的选择会清空，生成的素材副本仍保留。\n\n将写回\n"+String.Join("\n",paths))) return;
            try { MateConfig.RestoreGroups(chosen,launcher,true); }
            finally { RefreshAfterRestore(paths); Navigate(4); }
            Info("已还原 "+chosen.Count+" 次修改。重开伴侣后生效。");
        }

        void RefreshAfterRestore(string[] paths)
        {
            ResetConfig();
            var names=new HashSet<string>(paths.Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
            if (names.Contains("settings.json") || names.Contains("live-atom-settings.json")) ResetQuality();
            if (names.Contains("sourceStore.json") || names.Contains("settings.json"))
            {
                ResetCapture();
                captureBackup=null;
                if (report!=null && paths.Contains(report.Input,StringComparer.OrdinalIgnoreCase)) ResetScene();
            }
            if (names.Any(n=>n.EndsWith("Store.json",StringComparison.OrdinalIgnoreCase))) ResetFeatures();
            backup=lastBackup=null;
        }
    }
}
