using System;
using System.IO;
using System.IO.Compression;
#if !PORTABLE
using System.Drawing;
using System.Drawing.Imaging;
#endif
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net;
#if !PORTABLE
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Media;
#else
using System.Text.Json;
#endif
using MapData=System.Collections.Generic.Dictionary<string,Slot>;

sealed partial class Runtime {
    string PathFor(object value){
        if(baseFolder==null) FileCommand("filesFolder",new object[0]);
        return ResolveFile(Text(value));
    }
    static object Encode(object value,int depth,HashSet<object> visiting){
        if(depth>80)throw new Exception("JSON nesting is too deep.");
        if(value is Slot || value is Job)throw new Exception("JSON cannot store pointers or jobs.");
        if(!(value is Values) && !(value is MapData))return value;
        if(!visiting.Add(value))throw new Exception("JSON cannot store a circular reference.");
        object result;
        if(value is Values)result=Data(value).Select(v=>Encode(v,depth+1,visiting)).ToArray();
        else result=Map(value).ToDictionary(k=>k.Key,k=>Encode(k.Value.Value,depth+1,visiting));
        visiting.Remove(value);
        return result;
    }
    static object Decode(object v){
        var m=v as Dictionary<string,object>;
        if(m!=null)return m.ToDictionary(x=>x.Key,x=>new Slot(Decode(x.Value),false));
        if(v is object[])return Make(((object[])v).Select(Decode).ToArray());
        if(v==null || v is string || v is bool)return v;
        return Finite(Convert.ToDouble(v));
    }
#if PORTABLE
    static string Json(object v){return JsonSerializer.Serialize(Encode(v,0,new HashSet<object>()));}
    static object DecodeJson(JsonElement v){
        switch(v.ValueKind){
            case JsonValueKind.Array:return Make(v.EnumerateArray().Select(DecodeJson).ToArray());
            case JsonValueKind.Object:return v.EnumerateObject().ToDictionary(p=>p.Name,p=>new Slot(DecodeJson(p.Value),false));
            case JsonValueKind.String:return v.GetString();
            case JsonValueKind.Number:return Finite(v.GetDouble());
            case JsonValueKind.Null:return null;
            default:return v.GetBoolean();
        }
    }
#else
    static string Json(object v){return new JavaScriptSerializer().Serialize(Encode(v,0,new HashSet<object>()));}
#endif
    string Request(string url,string body){
        Uri uri;
        if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!="https")throw new Exception("Use an HTTPS address.");
        var request=(HttpWebRequest)WebRequest.Create(uri);
        request.Timeout=request.ReadWriteTimeout=15000;
        request.AllowAutoRedirect=false;
        using(Cancel.Register(request.Abort)){
            try{
                if(body!=null){
                    request.Method="POST";request.ContentType="application/json";
                    byte[] data=Encoding.UTF8.GetBytes(body);
                    using(var s=request.GetRequestStream())s.Write(data,0,data.Length);
                }
                using(var response=(HttpWebResponse)request.GetResponse()){
                    if((int)response.StatusCode>=300)throw new Exception("Use the final HTTPS URL.");
                    using(var reader=new StreamReader(response.GetResponseStream())){
                        var result=new StringBuilder();char[] buf=new char[8192];int n;
                        while((n=reader.Read(buf,0,buf.Length))>0){Poll();if(result.Length+n>8000000)throw new Exception("Response exceeds 8 million characters.");result.Append(buf,0,n);}
                        return result.ToString();
                    }
                }
            }catch(WebException e){if(e.Response!=null)e.Response.Dispose();Poll();throw;}
        }
    }
#if !PORTABLE
    static string Clip(string value){
        string result=null;Exception error=null;
        var thread=new Thread(delegate(){try{if(value==null)result=Clipboard.GetText();else if(value.Length==0)Clipboard.Clear();else Clipboard.SetText(value);}catch(Exception e){error=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(error!=null)throw error;
        return result;
    }
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx([In,Out] byte[] status);
    static void SavePng(Bitmap image,string path){
        using(var file=File.Open(path,FileMode.CreateNew,FileAccess.Write))image.Save(file,ImageFormat.Png);
    }
    static void Chart(Values data,string path,bool bars){
        int n=data.Count;
        if(n==0)throw new Exception("Add at least one chart value.");
        double high=1;
        for(int i=0;i<n;i++){double x=data.Number(i);if(x<0)throw new Exception("Use nonnegative chart values.");high=Math.Max(high,x);}
        using(var bmp=new Bitmap(900,480))
        using(var g=Graphics.FromImage(bmp))
        using(var pen=new Pen(Color.Turquoise,3)){
            g.Clear(Color.FromArgb(27,30,40));g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for(int i=0;i<=4;i++){
                g.DrawLine(Pens.DimGray,96,424-i*96,872,424-i*96);
                g.DrawString((high*(i/4d)).ToString("G4"),SystemFonts.MessageBoxFont,Brushes.White,8,414-i*96);
            }
            float w=776f/n;
            PointF prev=PointF.Empty;
            for(int i=0;i<n;i++){
                var p=new PointF(96+w*(i+0.5f),424-(float)(data.Number(i)/high*384));
                if(bars)g.FillRectangle(Brushes.Turquoise,p.X-w*.34f,p.Y,w*.68f,424-p.Y);
                else {if(i>0)g.DrawLine(pen,prev,p);g.FillEllipse(Brushes.Coral,p.X-4,p.Y-4,8,8);}
                if(n<=25)g.DrawString(i.ToString(),SystemFonts.MessageBoxFont,Brushes.White,p.X-5,436);
                prev=p;
            }
            SavePng(bmp,path);
        }
    }
#endif
    static double[][] Matrix(object x){
        var a=Data(x).Select(row=>ListOf(row).SelectNumbers()).ToArray();
        if(a.Length==0 || a[0].Length==0 || a.Any(row=>row.Length!=a[0].Length))throw new Exception("Use a nonempty rectangular list of rows.");
        return a;
    }
    object MatrixOp(string op,object x,object y){
        int n=op=="identity"?Size(x):0;
        if(n>2048)throw new Exception("Identity matrices support up to 2048 rows.");
        var a=op=="identity"?null:Matrix(x);
        var b=op=="matrixMultiply"?Matrix(y):null;
        if(b!=null && a[0].Length!=b.Length)throw new Exception("Left column count must match right row count.");
        int rows=a==null?n:b==null?a[0].Length:a.Length;
        int cols=a==null?n:b==null?a.Length:b[0].Length;
        if((long)rows*cols>16000000)throw new Exception("Matrix is too large.");
        var result=new Values();
        var outputs=new Values[rows];
        Action<int> compute=i=>{
            Poll();
            var row=new double[cols];
            if(a==null)row[i]=1;
            else if(b==null){for(int j=0;j<cols;j++)row[j]=a[j][i];}
            else {
                for(int k=0;k<b.Length;k++){
                    if((k&255)==0)Poll();
                    for(int j=0;j<cols;j++)row[j]+=a[i][k]*b[k][j];
                }
                for(int j=0;j<cols;j++)Finite(row[j]);
            }
            outputs[i]=new Values(row);
        };
        if(b!=null && rows>=8 && (long)rows*cols*b.Length>1500000)
            Parallel.For(0,rows,new ParallelOptions{CancellationToken=Cancel},compute);
        else for(int i=0;i<rows;i++)compute(i);
        foreach(var row in outputs)result.Add(row);
        return result;
    }
#if PORTABLE
    public void FinishSound(){}
    public void FinishWindows(){}
    object WindowCommand(string name,object[] a){throw new PlatformNotSupportedException("Use Kaze for Windows for desktop apps.");}
#else
    SoundPlayer sound;
    public void FinishSound(){if(sound!=null){sound.Stop();sound.Dispose();sound=null;}}
#endif
    public Action<string> ColorOutput {get;set;}
    public Action<int,int> MoveCursor {get;set;}
    object Tools(string op,object[] a){
        object x=a.Length>0?a[0]:null,y=a.Length>1?a[1]:null;
        switch(op){
#if !PORTABLE
            case "playSound":case "loopSound":
                if(sound!=null)sound.Dispose();
                sound=new SoundPlayer(PathFor(x));sound.Load();
                if(op=="loopSound")sound.PlayLooping();else sound.Play();return null;
            case "stopSound":if(sound!=null)sound.Stop();return null;
            case "imageWidth":case "imageHeight":case "resizeImage":
                using(var image=Image.FromFile(PathFor(x))){
                    if(op=="imageWidth")return (double)image.Width;
                    if(op=="imageHeight")return (double)image.Height;
                    int width=Size(a[2]),height=Size(a[3]);
                    if(width==0||height==0||(long)width*height>32000000)throw new Exception("Use a positive image size up to 32 megapixels.");
                    using(var copy=new Bitmap(image,width,height))SavePng(copy,PathFor(y));
                    return null;
                }
            case "lineChart":case "barChart":Chart(ListOf(x),PathFor(y),op=="barChart");return null;
#endif
            case "fallDistance":return Num(y)*Num(x)*Num(x)/2;
            case "nextSpeed":return Num(x)+Num(y)*Num(a[2]);
            case "circlesTouch":
                double dx=Num(x)-Num(a[3]),dy=Num(y)-Num(a[4]),r=Num(a[2])+Num(a[5]);
                return dx*dx+dy*dy<=r*r;
            case "transpose":case "identity":case "matrixMultiply":return MatrixOp(op,x,y);
            case "cpuCount":return (double)Environment.ProcessorCount;
            case "isReady":if(!(x is Job))throw new Exception("Expected an async job.");return ((Job)x).Task.IsCompleted;
            case "parallelScale":
                var data=ListOf(x);double factor=Num(y);
                if(data.Count<65536)return VectorOp("scale",data,y);
                var values=new double[data.Count];
                Parallel.For(0,(values.Length+8191)/8192,new ParallelOptions{CancellationToken=Cancel},chunk=>{
                    int end=Math.Min(values.Length,(chunk+1)*8192);
                    for(int i=chunk*8192;i<end;i++)values[i]=Finite(data.Number(i)*factor);
                });
                return new Values(values);
            case "expect":case "expectNear":
                if(op=="expect" ? !Equals(x,y) : Math.Abs(Num(x)-Num(y))>Num(a[2]))
                    throw new Exception("Expected "+Format(y)+", received "+Format(x)+".");
                return true;
            case "matches":case "replaceMatches":case "findMatches":
                var re=new Regex(Text(y),RegexOptions.None,TimeSpan.FromMilliseconds(400));
                if(op=="matches")return re.IsMatch(Text(x));
                if(op=="replaceMatches")return re.Replace(Text(x),Text(a[2]));
                return Make(re.Matches(Text(x)).Cast<Match>().Select(m=>m.Value).ToArray());
            case "toJson":return Json(x);
#if PORTABLE
            case "fromJson":using(var doc=JsonDocument.Parse(Text(x)))return DecodeJson(doc.RootElement);
#else
            case "fromJson":return Decode(new JavaScriptSerializer().DeserializeObject(Text(x)));
#endif
            case "getTextFrom":case "postJson":return Request(Text(x),op=="postJson"?Json(y):null);
            case "osName":return Environment.OSVersion.VersionString;
            case "memoryUsed":case "cpuTime":using(var p=Process.GetCurrentProcess())return op=="cpuTime"?p.TotalProcessorTime.TotalMilliseconds:(double)p.WorkingSet64;
#if PORTABLE
            case "memoryTotal":return (double)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
#else
            case "memoryTotal":var status=new byte[64];status[0]=64;if(!GlobalMemoryStatusEx(status))throw new Exception("Memory size unavailable.");return (double)BitConverter.ToUInt64(status,8);
            case "copyTextToClipboard":return Clip(Text(x));
            case "clipboardText":return Clip(null);
#endif
            case "querySql":case "executeSql":
                try{return Sql(PathFor(x),Text(y),ListOf(a[2]),op=="querySql");}
                catch(DllNotFoundException){throw new Exception("SQLite is unavailable. Install the system SQLite 3 runtime.");}
            case "zipFile":
                string src=PathFor(x);
                if(!File.Exists(src))throw new FileNotFoundException("Missing ZIP source.",src);
                using(var archive=ZipFile.Open(PathFor(y),ZipArchiveMode.Create))archive.CreateEntryFromFile(src,Path.GetFileName(src));
                return null;
            case "zipEntries":case "zipText":case "unzipFile":
                using(var archive=ZipFile.OpenRead(PathFor(x))){
                    if(op=="zipEntries")return Make(archive.Entries.Select(e=>e.FullName).ToArray());
                    var entry=archive.GetEntry(Text(y));
                    if(entry==null)throw new Exception("No such ZIP entry.");
                    using(var input=entry.Open()){
                        if(op=="zipText"){
                            if(entry.Length>16000000)throw new Exception("Entry too large for zipText.");
                            using(var reader=new StreamReader(input))return reader.ReadToEnd();
                        }
                        using(var output=File.Open(PathFor(a[2]),FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
                        return null;
                    }
                }
            case "progressBar":
                if(Num(y)<=0)throw new Exception("Use a positive total.");
                int done=(int)Math.Round(Clamp(Num(x)/Num(y),0,1)*20);
                return "["+new string('#',done)+new string('-',20-done)+"]";
            case "terminalColor":case "resetColors":
                string color=op=="resetColors"?"":Text(x);
                Flush();
                if(ColorOutput!=null)ColorOutput(color);
                else if(color=="")Console.ResetColor();else Console.ForegroundColor=(ConsoleColor)Enum.Parse(typeof(ConsoleColor),color,true);
                return null;
            case "cursorAt":Flush();if(MoveCursor!=null)MoveCursor(Int(x),Int(y));else Console.SetCursorPosition(Int(x),Int(y));return null;
            default:return Extra(op,a);
        }
    }
}

