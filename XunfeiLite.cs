using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyTitle("轻声 QingSheng")]
[assembly:System.Reflection.AssemblyProduct("轻声 QingSheng")]
[assembly:System.Reflection.AssemblyVersion("0.3.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.3.0.0")]

namespace XunfeiLite {
class MicrophoneUnavailableException : Exception {public MicrophoneUnavailableException(string message):base(message){}}
static class Program {
 [STAThread] static void Main(string[] args) {
#if TESTING
  if(args.Contains("--self-test")){ try{ SelfTest.Run(); }catch(Exception ex){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt"),ex.GetType().FullName+" "+ex.Message+"\r\n"+ex.StackTrace);Environment.ExitCode=1;} return; }
#endif
  bool fresh; using(var mutex=new Mutex(true,"Local\\XunfeiLite.Singleton",out fresh)) {
   if(!fresh)return; Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new Host());
  }
 }
}
class Credentials {
 public string AppId="", ApiKey="", ApiSecret="";
 static string PathName { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XunfeiLite","credentials.bin"); } }
 public static Credentials Load(){try{return new JavaScriptSerializer().Deserialize<Credentials>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathName),null,DataProtectionScope.CurrentUser)));}catch{return new Credentials();}}
 public void Save(){Directory.CreateDirectory(Path.GetDirectoryName(PathName));File.WriteAllBytes(PathName,ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)),null,DataProtectionScope.CurrentUser));}
 public bool Valid {get{return !string.IsNullOrWhiteSpace(AppId)&&!string.IsNullOrWhiteSpace(ApiKey)&&!string.IsNullOrWhiteSpace(ApiSecret);}}
}
class HotkeyConfig {
 public int Key=(int)Keys.F5; public uint Modifiers=0;
 static string FileName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XunfeiLite","hotkey.json");}}
 public static HotkeyConfig Load(){try{var c=new JavaScriptSerializer().Deserialize<HotkeyConfig>(File.ReadAllText(FileName));if(c.Key<(int)Keys.F1||c.Key>(int)Keys.F12||(c.Modifiers&~7u)!=0)throw new Exception();return c;}catch{return new HotkeyConfig();}}
 public void Save(){Directory.CreateDirectory(Path.GetDirectoryName(FileName));File.WriteAllText(FileName,new JavaScriptSerializer().Serialize(this));}
 public override string ToString(){return ((Modifiers&2)!=0?"Ctrl+":"")+((Modifiers&1)!=0?"Alt+":"")+((Modifiers&4)!=0?"Shift+":"")+((Keys)Key).ToString();}
}
class Session : IRecognitionPart {
 Credentials c;AppOptions options;Action<string> partial;ClientWebSocket ws=new ClientWebSocket();CancellationTokenSource cancel=new CancellationTokenSource();BlockingCollection<byte[]> queue=new BlockingCollection<byte[]>(200);Recorder recorder;Task sender;Task<string> receiver;
 public Session(Credentials c,AppOptions options,Action<string> partial){this.c=c;this.options=options;this.partial=partial;cancel.CancelAfter(TimeSpan.FromSeconds(75));}
 public static string Url(Credentials c,string date){const string host="iat-api.xfyun.cn";string source="host: "+host+"\ndate: "+date+"\nGET /v2/iat HTTP/1.1";string sig;using(var h=new HMACSHA256(Encoding.UTF8.GetBytes(c.ApiSecret)))sig=Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(source)));string auth="api_key=\""+c.ApiKey+"\", algorithm=\"hmac-sha256\", headers=\"host date request-line\", signature=\""+sig+"\"";return "wss://"+host+"/v2/iat?authorization="+Uri.EscapeDataString(Convert.ToBase64String(Encoding.UTF8.GetBytes(auth)))+"&date="+Uri.EscapeDataString(date)+"&host="+host;}
 public Task<string> Completion {get{return receiver;}}
 public void StopCapture(){if(recorder!=null){recorder.Dispose();recorder=null;}if(!queue.IsAddingCompleted)queue.CompleteAdding();}
 public async Task Connect(){var connect=ws.ConnectAsync(new Uri(Url(c,DateTime.UtcNow.ToString("r"))),cancel.Token);if(await Task.WhenAny(connect,Task.Delay(10000))!=connect){cancel.Cancel();throw new Exception("连接超时，请检查网络。");}await connect;receiver=Receive();sender=Task.Run(()=>Send());}
 public void PushAudio(byte[] bytes){if(queue.IsAddingCompleted||!queue.TryAdd(bytes))throw new Exception("网络发送积压，已停止录音以避免丢失音频。");}
 public void Seal(){StopCapture();}
 public void Start(){recorder=new Recorder(bytes=>{if(!queue.TryAdd(bytes))cancel.Cancel();});recorder.Start();}
 async Task Send(){bool first=true;foreach(var bytes in queue.GetConsumingEnumerable(cancel.Token)){await Frame(first?0:1,bytes);first=false;}if(first)await Frame(0,new byte[0]);await Frame(2,new byte[0]);}
 async Task Frame(int status,byte[] bytes){var payload=new Dictionary<string,object>();if(status==0){payload["common"]=new{app_id=c.AppId};payload["business"]=options.Business();}payload["data"]=new{status=status,format="audio/L16;rate=16000",encoding="raw",audio=Convert.ToBase64String(bytes)};byte[] data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload));await ws.SendAsync(new ArraySegment<byte>(data),WebSocketMessageType.Text,true,cancel.Token);}
 async Task<string> Receive(){var segments=new SortedDictionary<int,string>();var buffer=new byte[8192];while(true){using(var mem=new MemoryStream()){WebSocketReceiveResult frame;do{frame=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),cancel.Token);if(frame.MessageType==WebSocketMessageType.Close)throw new Exception("服务端提前关闭连接。");mem.Write(buffer,0,frame.Count);if(mem.Length>1048576)throw new Exception("响应过大。");}while(!frame.EndOfMessage);var root=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(mem.ToArray())) as Dictionary<string,object>;int code=Convert.ToInt32(root["code"]);if(code!=0)throw new Exception("讯飞 "+code+"："+Convert.ToString(root["message"]));if(!root.ContainsKey("data"))continue;var data=(Dictionary<string,object>)root["data"];if(data.ContainsKey("result")){Apply(segments,(Dictionary<string,object>)data["result"]);if(partial!=null)partial(string.Concat(segments.Values));}if(Convert.ToInt32(data["status"])==2)return string.Concat(segments.Values);}}}
 public static void Apply(SortedDictionary<int,string> segments,Dictionary<string,object> r){if(r.ContainsKey("pgs")&&Convert.ToString(r["pgs"])=="rpl"&&r.ContainsKey("rg")){var rg=(System.Collections.IList)r["rg"];foreach(int key in segments.Keys.Where(k=>k>=Convert.ToInt32(rg[0])&&k<=Convert.ToInt32(rg[1])).ToArray())segments.Remove(key);}var text=new StringBuilder();foreach(Dictionary<string,object> word in (System.Collections.IList)r["ws"]){var cw=(System.Collections.IList)word["cw"];if(cw.Count>0)text.Append(((Dictionary<string,object>)cw[0])["w"]);}segments[Convert.ToInt32(r["sn"])]=text.ToString();}
 public async Task<string> Finish(){StopCapture();if(sender==null)throw new Exception("连接尚未完成，请稍后重试。");var all=Task.WhenAll(sender,receiver);if(await Task.WhenAny(all,Task.Delay(12000))!=all){Cancel();throw new Exception("等待结果超时。");}await all;return receiver.Result;}
 public void Cancel(){cancel.Cancel();ws.Abort();}
 public void Dispose(){if(recorder!=null){recorder.Dispose();recorder=null;}cancel.Cancel();ws.Dispose();}
}
class MicDevice {public int Id;public string Name;public MicDevice(int id,string name){Id=id;Name=name;}public override string ToString(){return Name;}}
class Recorder : IDisposable {
 public static void ApplyGain(byte[] bytes,int percent){if(percent==100)return;percent=Math.Max(0,Math.Min(400,percent));for(int i=0;i+1<bytes.Length;i+=2){int sample=(short)(bytes[i]|bytes[i+1]<<8);sample=Math.Max(short.MinValue,Math.Min(short.MaxValue,sample*percent/100));bytes[i]=(byte)(sample&255);bytes[i+1]=(byte)((sample>>8)&255);}}
 [StructLayout(LayoutKind.Sequential)] struct Format{public ushort tag,channels;public uint rate,bytes;public ushort align,bits,extra;}
 [StructLayout(LayoutKind.Sequential)] struct Header{public IntPtr data;public uint length,recorded;public UIntPtr user;public uint flags,loops;public IntPtr next;public UIntPtr reserved;}
 [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h,uint id,ref Format f,IntPtr callback,IntPtr instance,uint flags);
 [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h,IntPtr header,uint size);
 [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h,IntPtr header,uint size);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Caps {public ushort manufacturer,product;public uint version;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string name;public uint formats;public ushort channels,reserved;}
 [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
 [DllImport("winmm.dll",CharSet=CharSet.Unicode)] static extern int waveInGetDevCapsW(UIntPtr id,out Caps caps,uint size);
 public static List<MicDevice> Devices(){var result=new List<MicDevice>{new MicDevice(-1,"系统默认麦克风")};for(uint i=0;i<waveInGetNumDevs();i++){Caps caps;if(waveInGetDevCapsW((UIntPtr)i,out caps,(uint)Marshal.SizeOf(typeof(Caps)))==0)result.Add(new MicDevice((int)i,caps.name));}return result;}
 public static int ResolveDevice(AppOptions o,List<MicDevice> devices){if(o.MicrophoneId<0){if(!devices.Any(d=>d.Id>=0))throw new MicrophoneUnavailableException("未检测到麦克风，请连接设备后重试。");return -1;}var match=devices.FirstOrDefault(d=>d.Id==o.MicrophoneId&&d.Name==o.MicrophoneName)??devices.FirstOrDefault(d=>d.Id>=0&&d.Name==o.MicrophoneName);if(match==null)throw new MicrophoneUnavailableException("所选麦克风已断开，请在设置中重新选择设备。");return match.Id;}
 public static int Level(byte[] bytes){double sum=0;int n=bytes.Length/2;if(n==0)return 0;for(int i=0;i+1<bytes.Length;i+=2){double v=(short)(bytes[i]|bytes[i+1]<<8)/32768.0;sum+=v*v;}double db=20*Math.Log10(Math.Sqrt(sum/n)+1e-9);return Math.Max(0,Math.Min(100,(int)((db+60)*100/60)));}
 int device=-1;
 public Recorder(Action<byte[]> consume,int device):this(consume){this.device=device;}
 [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
 [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
 [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h,IntPtr header,uint size);
 [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
 IntPtr handle;readonly Action<byte[]> consume;readonly List<IntPtr> headers=new List<IntPtr>();volatile bool closing;uint size=(uint)Marshal.SizeOf(typeof(Header));
 readonly AutoResetEvent signal=new AutoResetEvent(false);readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>();Task captureTask;int started,disposed,nextBuffer;
 // If a broken driver refuses to release a buffer, keep its memory and event alive.
 static readonly List<Recorder> retained=new List<Recorder>();
 public Recorder(Action<byte[]> consume){this.consume=consume;}
 static void Check(int code){if(code==0)return;if(code==4)throw new MicrophoneUnavailableException("麦克风设备正在被占用，可能是独占模式。请关闭占用应用的录音或更换麦克风后重试。");if(code==2||code==6)throw new MicrophoneUnavailableException("麦克风不可用或驱动未就绪，请刷新设备列表后重新选择。");throw new MicrophoneUnavailableException("麦克风错误 "+code+"，请检查录音设备和麦克风权限。");}
 public void Start(){
  if(Interlocked.Exchange(ref started,1)!=0)throw new InvalidOperationException("录音已经启动。");
  captureTask=Task.Run(()=>CaptureLoop());
  if(Task.WhenAny(ready.Task,Task.Delay(3000)).GetAwaiter().GetResult()!=ready.Task){Dispose();throw new MicrophoneUnavailableException("麦克风启动超时，请检查设备连接或占用情况。");}
  ready.Task.GetAwaiter().GetResult();
 }
 void ReadCompleted(bool requeue){for(int n=0;n<headers.Count;n++){IntPtr p=headers[nextBuffer];var head=(Header)Marshal.PtrToStructure(p,typeof(Header));if((head.flags&1)==0)break;nextBuffer=(nextBuffer+1)%headers.Count;if(head.recorded>0){var bytes=new byte[head.recorded];Marshal.Copy(head.data,bytes,0,bytes.Length);consume(bytes);}if(requeue&&!closing)Check(waveInAddBuffer(handle,p,size));}}
 void CaptureLoop(){
  try{
   var f=new Format{tag=1,channels=1,rate=16000,bytes=32000,align=2,bits=16};
   Check(waveInOpen(out handle,unchecked((uint)device),ref f,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
   if(closing)return;
   for(int i=0;i<8;i++){var h=new Header{data=Marshal.AllocHGlobal(1280),length=1280};IntPtr p=Marshal.AllocHGlobal((int)size);Marshal.StructureToPtr(h,p,false);headers.Add(p);Check(waveInPrepareHeader(handle,p,size));Check(waveInAddBuffer(handle,p,size));}
   Check(waveInStart(handle));ready.TrySetResult(true);
   while(!closing){signal.WaitOne(100);if(!closing)ReadCompleted(true);}
  }catch(Exception ex){ready.TrySetException(ex is MicrophoneUnavailableException?ex:new MicrophoneUnavailableException("麦克风采集异常，请重新连接设备后重试。"));}
  finally{
   closing=true;bool safe=true;
   try{
    if(handle!=IntPtr.Zero){int reset=waveInReset(handle);if(reset==0){try{ReadCompleted(false);}catch{}}foreach(var p in headers){var head=(Header)Marshal.PtrToStructure(p,typeof(Header));if((head.flags&2)!=0&&waveInUnprepareHeader(handle,p,size)!=0){safe=false;continue;}Marshal.FreeHGlobal(head.data);Marshal.FreeHGlobal(p);}if(waveInClose(handle)!=0)safe=false;handle=IntPtr.Zero;}
   }catch{safe=false;}
   if(safe){headers.Clear();signal.Dispose();}else lock(retained)retained.Add(this);
  }
 }
 public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;closing=true;try{signal.Set();}catch(ObjectDisposedException){}if(captureTask!=null){try{captureTask.Wait(500);}catch(AggregateException){}}else signal.Dispose();}

}
static class Native {
 [StructLayout(LayoutKind.Sequential)] public struct Input {public uint type;public InputUnion data;}
 [StructLayout(LayoutKind.Explicit)] public struct InputUnion {[FieldOffset(0)] public KeyboardInput keyboard;[FieldOffset(0)] public MouseInput mouse;}
 [StructLayout(LayoutKind.Sequential)] public struct KeyboardInput {public ushort key,scan;public uint flags,time;public UIntPtr extra;}
 [StructLayout(LayoutKind.Sequential)] public struct MouseInput {public int x,y;public uint mouseData,flags,time;public UIntPtr extra;}
 [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
 public static Input[] TextInputs(string text){var result=new List<Input>();foreach(char ch in text){if(ch=='\r')continue;bool special=ch=='\n'||ch=='\t';ushort vk=special?(ushort)(ch=='\n'?13:9):(ushort)0;ushort scan=special?(ushort)0:(ushort)ch;uint flag=special?0u:4u;result.Add(new Input{type=1,data=new InputUnion{keyboard=new KeyboardInput{key=vk,scan=scan,flags=flag}}});result.Add(new Input{type=1,data=new InputUnion{keyboard=new KeyboardInput{key=vk,scan=scan,flags=flag|2u}}});}return result.ToArray();}
 public static bool UsesCharacterMessages(string processName){return string.Equals(processName,"Weixin",StringComparison.OrdinalIgnoreCase)||string.Equals(processName,"WeChat",StringComparison.OrdinalIgnoreCase);}
 static bool IsWeChat(IntPtr window){try{uint pid;GetWindowThreadProcessId(window,out pid);using(var p=System.Diagnostics.Process.GetProcessById((int)pid))return UsesCharacterMessages(p.ProcessName);}catch{return false;}}
 static void CheckTarget(IntPtr expectedWindow){if(GetForegroundWindow()!=expectedWindow)throw new Exception("输入期间窗口已切换，已停止。可在托盘查看完整结果。");}
 [DllImport("user32.dll",EntryPoint="PostMessageW",SetLastError=true)] static extern bool PostMessage(IntPtr window,uint message,UIntPtr wParam,IntPtr lParam);
 [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
 public static char[] CharacterMessages(string text){return text.Replace("\r\n","\n").Replace("\r","\n").ToCharArray();}
 static IntPtr FocusedInputWindow(IntPtr target){uint pid;uint thread=GetWindowThreadProcessId(target,out pid);var info=new GuiInfo{size=(uint)Marshal.SizeOf(typeof(GuiInfo))};if(GetGUIThreadInfo(thread,ref info)&&info.focus!=IntPtr.Zero&&(info.focus==target||IsChild(target,info.focus)))return info.focus;return target;}
 static void TypeCharacters(string text,IntPtr target,Func<bool> stopped){
  CheckTarget(target);IntPtr input=FocusedInputWindow(target);
  foreach(char ch in CharacterMessages(text)){
   if(stopped())return;CheckTarget(target);
   if(FocusedInputWindow(target)!=input)throw new Exception("输入控件焦点已切换，已停止。可在托盘查看完整结果。");
   if(!PostMessage(input,0x102,new UIntPtr((uint)ch),new IntPtr(1)))throw new Exception("字符消息发送失败，可在托盘查看完整结果。");
  }
 }
 public static async Task TypeUnicodeAsync(string text,IntPtr expectedWindow,int hotkey,Func<bool> stopped,bool globalWmChar){
  for(int n=0;n<100;n++){
   if(stopped())return;CheckTarget(expectedWindow);
   bool held=(GetAsyncKeyState(hotkey)&0x8000)!=0||(GetAsyncKeyState(16)&0x8000)!=0||(GetAsyncKeyState(17)&0x8000)!=0||(GetAsyncKeyState(18)&0x8000)!=0;
   if(!held)break;if(n==99)throw new Exception("快捷键或修饰键仍未松开，未输入文字。可在托盘查看完整结果。");await Task.Delay(20);
  }
  if(globalWmChar||IsWeChat(expectedWindow)){TypeCharacters(text,expectedWindow,stopped);return;}
  var inputs=TextInputs(text);
  for(int i=0;i<inputs.Length;i+=64){
   if(stopped())return;CheckTarget(expectedWindow);var batch=inputs.Skip(i).Take(64).ToArray();
   if(SendInput((uint)batch.Length,batch,Marshal.SizeOf(typeof(Input)))!=(uint)batch.Length)throw new Exception("直接输入被目标程序拦截。请检查目标窗口权限；可在托盘查看识别结果。");
  }
 }
 [StructLayout(LayoutKind.Sequential)] struct GuiInfo {public uint size,flags;public IntPtr active,focus,capture,menuOwner,moveSize,caret;public int left,top,right,bottom;}
 [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
 [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h,int id);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
#if TESTING
static class SelfTest {
 public static void Run(){FeatureTests.Run();if(Marshal.SizeOf(typeof(Native.Input))!=40)throw new Exception("x64 INPUT layout failed");var typed=Native.TextInputs("中A😀\r\n\t");if(typed.Length!=12||typed[0].data.keyboard.scan!='中'||typed[0].data.keyboard.flags!=4||typed[1].data.keyboard.flags!=6||typed[8].data.keyboard.key!=13||typed[10].data.keyboard.key!=9)throw new Exception("Unicode input test failed");var j=new JavaScriptSerializer();var s=new SortedDictionary<int,string>();Session.Apply(s,j.Deserialize<Dictionary<string,object>>("{\"sn\":0,\"ws\":[{\"cw\":[{\"w\":\"你\"}]}]}"));Session.Apply(s,j.Deserialize<Dictionary<string,object>>("{\"sn\":1,\"pgs\":\"rpl\",\"rg\":[0,0],\"ws\":[{\"cw\":[{\"w\":\"你好。\"}]}]}"));if(string.Concat(s.Values)!="你好。")throw new Exception("Replacement test failed");var c=new Credentials{AppId="test",ApiKey="key",ApiSecret="secret"};string url=Session.Url(c,"Tue, 10 Jul 2019 07:35:43 GMT");if(!url.StartsWith("wss://iat-api.xfyun.cn/v2/iat?authorization="))throw new Exception("URL test failed");File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt"),"PASS: 55s segmentation (1/55/110/125s), exact PCM ordering, ordered asynchronous finals, microphone selection/persistence/missing-device recovery and level meter; ASR parameter mapping (Mandarin/English/dialect), settings round-trip, geometry recovery, validation, microphone icon; Unicode input events (Chinese, ASCII, surrogate pair, newline, tab), x64 INPUT layout, dynamic replacement, WebSocket authentication URL\r\n");}
}
#endif
}





