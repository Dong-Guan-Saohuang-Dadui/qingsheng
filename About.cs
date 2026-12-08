using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace XunfeiLite {
class AboutWindow : Form {
 public const string Repository="https://github.com/Dong-Guan-Saohuang-Dadui/qingsheng";
 public static Version CurrentVersion {get{return Assembly.GetExecutingAssembly().GetName().Version;}}
 public static string VersionText {get{return "v"+CurrentVersion.ToString(3);}}
 readonly Label result=new Label{AutoSize=true,MaximumSize=new Size(450,0),Text="点击检查更新，查询 GitHub 最新正式发行版"};
 readonly Button check=new Button{Text="检查更新",AutoSize=true};bool checking;
 public AboutWindow(){
  Text="关于轻声";Font=new Font("Microsoft YaHei UI",9);ClientSize=new Size(490,320);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(20),AutoScroll=true};Controls.Add(panel);
  panel.Controls.Add(new Label{Text="轻声 QingSheng",Font=new Font(Font,FontStyle.Bold),AutoSize=true});
  panel.Controls.Add(new Label{Text="当前版本："+VersionText,AutoSize=true,Margin=new Padding(3,10,3,10)});
  panel.Controls.Add(new Label{Text="轻量 Windows 语音输入工具 · MIT 开源",AutoSize=true});
  AddLink(panel,"GitHub 项目主页",Repository);AddLink(panel,"发行版与下载",Repository+"/releases");AddLink(panel,"反馈问题",Repository+"/issues");
  check.Click+=async(s,e)=>await CheckUpdate();panel.Controls.Add(check);panel.Controls.Add(result);
 }
 static void AddLink(Control panel,string text,string url){var link=new LinkLabel{Text=text,AutoSize=true,Margin=new Padding(3,7,3,7)};link.LinkClicked+=(s,e)=>{try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{MessageBox.Show("无法打开浏览器，请手动访问：\n"+url,"轻声");}};panel.Controls.Add(link);}
 internal static Version ParseVersion(string tag){if(string.IsNullOrWhiteSpace(tag))throw new FormatException();tag=tag.Trim();if(tag.StartsWith("v",StringComparison.OrdinalIgnoreCase))tag=tag.Substring(1);Version v;if(!Version.TryParse(tag,out v)||v.Build<0)throw new FormatException();return new Version(v.Major,v.Minor,v.Build,Math.Max(0,v.Revision));}
 static string FetchLatest(){ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;var request=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/Dong-Guan-Saohuang-Dadui/qingsheng/releases/latest");request.UserAgent="QingSheng/"+VersionText;request.Accept="application/vnd.github+json";request.Timeout=8000;request.ReadWriteTimeout=8000;using(var response=request.GetResponse())using(var reader=new StreamReader(response.GetResponseStream())){var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());if(data.ContainsKey("draft")&&Convert.ToBoolean(data["draft"])||data.ContainsKey("prerelease")&&Convert.ToBoolean(data["prerelease"]))throw new FormatException();return Convert.ToString(data["tag_name"]);}}
 public async Task CheckUpdate(){if(checking||IsDisposed)return;checking=true;check.Enabled=false;result.Text="正在查询 GitHub…";try{string tag=await Task.Run(()=>FetchLatest());if(IsDisposed)return;int comparison=ParseVersion(tag).CompareTo(CurrentVersion);result.Text=comparison>0?"发现新版本 "+tag+"，请点击“发行版与下载”查看更新":comparison==0?"当前已是最新正式版本":"GitHub 最新正式版为 "+tag+"，当前版本 "+VersionText+" 更新";}catch{if(!IsDisposed)result.Text="检查失败：网络不可达、GitHub 限流或返回格式异常，请稍后重试或手动查看发行版";}finally{checking=false;if(!IsDisposed)check.Enabled=true;}}
}
}
