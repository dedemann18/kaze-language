using System;
using System.IO;
using System.Text;
using System.Net;
using System.Collections.Generic;
using System.Threading;
using Headers=System.Collections.Generic.Dictionary<string,Slot>;

sealed partial class Runtime {
    static readonly HashSet<string> Verbs=new HashSet<string>{"GET","POST","PUT","PATCH","DELETE"};
    object WebCall(string op,object[] a){
        if(op=="env"){
            string key=Text(a[0]);
            if(!System.Text.RegularExpressions.Regex.IsMatch(key,@"^[A-Za-z_]\w*$"))throw new Exception("Use an environment variable name.");
            return Environment.GetEnvironmentVariable(key);
        }
        bool custom=op=="request",upload=op=="upload",download=op=="download";
        string verb=custom?Text(a[0]).ToUpperInvariant():upload?"POST":download?"GET":op=="putJson"?"PUT":op.ToUpperInvariant();
        if(!Verbs.Contains(verb))throw new Exception("Use GET, POST, PUT, PATCH or DELETE.");
        Uri url;
        if(!Uri.TryCreate(Text(a[custom?1:0]),UriKind.Absolute,out url)||url.UserInfo!=""||
           (url.Scheme!="https" && !(url.Scheme=="http" && url.IsLoopback)))
            throw new Exception("Use an HTTPS URL without embedded credentials. Local testing also accepts HTTP on loopback.");
        int timeout=custom?Int(a[4]):15000;
        if(timeout<1||timeout>120000)throw new Exception("Choose a timeout from 1 to 120000 milliseconds.");
        var r=(HttpWebRequest)WebRequest.Create(url);
        r.Method=verb;r.AllowAutoRedirect=false;r.Timeout=r.ReadWriteTimeout=timeout;
        r.UserAgent="Kaze";
        r.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        r.Accept="application/json";
        object body=custom?a[2]:a.Length>1&&!upload&&!download?a[1]:null;
        if(verb=="GET" && body!=null)throw new Exception("Use null for a GET request body.");
        if(upload)r.ContentType="application/octet-stream";
        else if(body!=null)r.ContentType=body is string?"text/plain; charset=utf-8":"application/json";
        if(custom && a[3]!=null){
            foreach(var pair in Map(a[3])){
                string name=pair.Key,value=Text(pair.Value.Value);
                if(value.Contains("\r")||value.Contains("\n"))throw new Exception("Use a single line for each header.");
                switch(name.ToLowerInvariant()){
                    case "content-type":r.ContentType=value;break;
                    case "accept":r.Accept=value;break;
                    case "user-agent":r.UserAgent=value;break;
                    default:
                        if(WebHeaderCollection.IsRestricted(name))throw new Exception("The HTTP client manages the "+name+" header.");
                        r.Headers[name]=value;break;
                }
            }
        }
        string target=download?PathFor(a[1]):null;
        if(download && File.Exists(target))throw new Exception("Choose a new download filename.");
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(Cancel))
        using(deadline.Token.Register(r.Abort)){
            deadline.CancelAfter(timeout);
            try{
                if(body!=null||upload){
                    using(Stream source=upload?(Stream)File.OpenRead(PathFor(a[1])):new MemoryStream(Encoding.UTF8.GetBytes(body as string??Json(body)))){
                        r.ContentLength=source.Length;
                        r.AllowWriteStreamBuffering=false;
                        using(var dst=r.GetRequestStream())Transfer(source,dst,deadline.Token,long.MaxValue);
                    }
                }
                HttpWebResponse response;
                try{response=(HttpWebResponse)r.GetResponse();}
                catch(WebException e){response=e.Response as HttpWebResponse;if(response==null)throw;}
                using(response)
                using(var input=response.GetResponseStream()){
                    int status=(int)response.StatusCode;
                    bool ok=status>=200&&status<300;
                    var headers=new Headers(StringComparer.OrdinalIgnoreCase);
                    foreach(var name in response.Headers.AllKeys)headers[name]=new Slot(response.Headers[name],false);
                    string data="";
                    if(download&&ok){
                        string temp=target+"."+Guid.NewGuid().ToString("N")+".part";
                        using(var file=File.Open(temp,FileMode.CreateNew,FileAccess.Write)){
                            try{Transfer(input,file,deadline.Token,long.MaxValue);}
                            catch{file.Close();File.Delete(temp);throw;}
                        }
                        try{File.Move(temp,target);}finally{if(File.Exists(temp))File.Delete(temp);}
                    }else using(var buffer=new MemoryStream()){
                        Transfer(input,buffer,deadline.Token,8388608);
                        data=Encoding.UTF8.GetString(buffer.GetBuffer(),0,(int)buffer.Length).TrimStart('\uFEFF');
                    }
                    return new Headers{{"status",new Slot((double)status,false)},{"ok",new Slot(ok,false)},
                        {"body",new Slot(data,false)},{"headers",new Slot(headers,false)}};
                }
            }catch(Exception e){
                Poll();
                var error=e as WebException;
                if(deadline.IsCancellationRequested || (error!=null&&error.Status==WebExceptionStatus.Timeout))
                    throw new Exception("Request timed out after "+timeout+" ms.");
                if(error!=null)throw new Exception("Request failed ("+error.Status+"). Check the server address, connection and HTTPS certificate.");
                throw;
            }
        }
    }
    static void Transfer(Stream from,Stream to,CancellationToken cancel,long limit){
        byte[] bytes=new byte[32768];int n;
        while((n=from.Read(bytes,0,bytes.Length))>0){
            cancel.ThrowIfCancellationRequested();
            if((limit-=n)<0)throw new Exception("Response exceeds 8 MiB. Use download(url, path) for large files.");
            to.Write(bytes,0,n);
        }
    }
}
