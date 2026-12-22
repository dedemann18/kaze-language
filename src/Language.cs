using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Linq.Expressions;
using E=System.Linq.Expressions.Expression;

static class Project {
    public static readonly string Home=Environment.GetEnvironmentVariable("KAZE_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Kaze");
    public static readonly string Packages=Path.Combine(Home,"packages");
    static readonly Lazy<Regex> directive=new Lazy<Regex>(()=>new Regex(@"(?m)^[ \t]*(?:\+[ \t]*""([^""\r\n]+\.(?i:kaze|kz))""|use[ \t]+([a-zA-Z_]\w*))[ \t]*(?:>>[^\n]*)?$"));
    public sealed class Origin {
        public int First,Original,Delta;
        public string File,Text;
        public bool Root;
        public int Line(int n){return Original+n-First;}
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string,List<Origin>> maps=new System.Runtime.CompilerServices.ConditionalWeakTable<string,List<Origin>>();
    public static Origin Locate(string text,int line){
        List<Origin> map;
        if(!maps.TryGetValue(text,out map))return null;
        int a=0,b=map.Count;
        while(a<b){int mid=(a+b)/2;if(map[mid].First<=line)a=mid+1;else b=mid;}
        return a==0?null:map[a-1];
    }
    public static string Expand(string code,string file) {
        code=code.Replace("\r\n","\n");
        if(((code.IndexOf('+')<0 || code.IndexOf('"')<0) && !code.Contains("use")) || !directive.Value.IsMatch(code))return code;
        var comparer=Path.DirectorySeparatorChar=='/'?StringComparer.Ordinal:StringComparer.OrdinalIgnoreCase;
        var seen=new HashSet<string>(comparer);
        var stack=new HashSet<string>(comparer);
        var map=new List<Origin>();
        var output=new StringBuilder();
        int size=0,line=1;
        Action<string,string,bool> read=null;
        read=(text,path,root)=>{
            if(stack.Count>48 || (size+=text.Length)>16000000)throw new Exception("Project is too large or deeply nested.");
            if(path!=null)stack.Add(path);
            int start=0,original=1;
            Action<int> emit=end=>{
                if(end<=start)return;
                map.Add(new Origin{File=path,Text=text,First=line,Original=original,Delta=start-output.Length,Root=root});
                output.Append(text,start,end-start);
                for(;start<end;start++)if(text[start]=='\n'){line++;original++;}
            };
            foreach(Match m in directive.Value.Matches(text)){
                emit(m.Index);
                string name;
                if(m.Groups[1].Success){
                    if(path==null)throw new Exception("Save the program before importing a local file.");
                    name=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path),m.Groups[1].Value));
                }else name=Path.GetFullPath(Path.Combine(Packages,m.Groups[2].Value+".kz"));
                if(stack.Contains(name))throw new Exception("Circular import of "+name);
                if(seen.Add(name)){
                    if(!File.Exists(name))throw new Exception("Cannot find module "+name);
                    read(File.ReadAllText(name).Replace("\r\n","\n"),name,false);
                }
                start=m.Index+m.Length;
                if(start<text.Length){output.Append('\n');line++;original++;start++;}
            }
            emit(text.Length);
            if(path!=null)stack.Remove(path);
        };
        read(code,file==null?null:Path.GetFullPath(file),true);
        string result=output.ToString();
        if(result.Length>0)maps.Add(result,map);
        return result;
    }
    static string Registry(){
        string path=Environment.GetEnvironmentVariable("KAZE_REGISTRY");
        if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))throw new Exception("Set KAZE_REGISTRY to a shared folder's full path first.");
        return path;
    }
    public static void Update(string file){
        string name=Path.GetFileNameWithoutExtension(file);
        if(!Regex.IsMatch(name,@"^[A-Za-z_]\w*$"))throw new Exception("Choose a package name.");
        if(file==name)file=Path.Combine(Registry(),name+".kz");
        string target=Path.Combine(Packages,name+".kz");
        if(!File.Exists(target)||!Regex.IsMatch(file,@"\.k(aze|z)$",RegexOptions.IgnoreCase))throw new Exception("Install a .kz or .kaze package first.");
        string tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.Copy(file,tmp);
        try{File.Replace(tmp,target,target+"."+DateTime.UtcNow.Ticks+".bak");}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static string[] Installed(){
        return Directory.Exists(Packages)?Directory.GetFiles(Packages,"*.kz").Select(Path.GetFileNameWithoutExtension).OrderBy(n=>n).ToArray():new string[0];
    }
    public static void Install(string file) {
        if(Regex.IsMatch(file,@"^[A-Za-z_]\w*$"))file=Path.Combine(Registry(),file+".kz");
        CopyPackage(file,Packages);
    }
    public static void Publish(string file){CopyPackage(file,Registry());}
    static void CopyPackage(string file,string target) {
        string name=Path.GetFileNameWithoutExtension(file);
        if(!Regex.IsMatch(name,@"^[A-Za-z_]\w*$") || !Regex.IsMatch(file,@"\.k(aze|z)$",RegexOptions.IgnoreCase))
            throw new Exception("Select a single .kz or .kaze file named after its package.");
        Directory.CreateDirectory(target);
        File.Copy(file,Path.Combine(target,name+".kz"),false);
    }
}
sealed partial class Compiler {
    public void Validate(){
        for(int pass=0;;pass++){try{Build();return;}catch(DynamicRequired){if(boxed)throw;if(pass>=7||dynamicNames.Count==0)boxed=true;}}
    }
    readonly Dictionary<string,List<E>> defaults=new Dictionary<string,List<E>>();
    readonly Dictionary<string,string[]> records=new Dictionary<string,string[]>();
    readonly Dictionary<string,string[]> small=new Dictionary<string,string[]>();
    void Candidate(string name,List<string> args){
        if(args.Count!=1 || workers.Contains(name) || runtime.Watch!=null || runtime.Profile!=null)return;
        int i=pos;while(tokens[i].Word=="\n")i++;
        if(tokens[i++].Word!="{")return;
        while(tokens[i].Word=="\n")i++;
        if(i+4>=tokens.Count || tokens[i++].Word!="return" || tokens[i++].Word!=args[0])return;
        string op=tokens[i++].Word,other=tokens[i++].Word;
        double value;
        if(!new[]{"+","-","*"}.Contains(op) || (other!=args[0] && !double.TryParse(other,NumberStyles.Float,CultureInfo.InvariantCulture,out value)))return;
        while(tokens[i].Word=="\n")i++;
        if(tokens[i].Word=="}")small[name]=new[]{op,other==args[0]?"":other};
    }
    readonly HashSet<string> workers=new HashSet<string>();
    bool worker;
    static readonly string[] types={"int","number","text","bool","list","map"};
    List<string> Parameters(string owner=null) {
        Need("(");
        var values=new List<E>();
        var names=Series(")",()=>{
            string id=Name();
            if(Take("=")){
                bool minus=Take("-");
                double n;
                if(double.TryParse(Word,NumberStyles.Float,CultureInfo.InvariantCulture,out n)){values.Add(E.Constant(Runtime.Finite(minus?-n:n)));pos++;}
                else if(!minus && Word.StartsWith("\"")){values.Add(E.Constant(StringValue(Word)));pos++;}
                else if(!minus && (Word=="true" || Word=="false")){values.Add(E.Constant(Word=="true"));pos++;}
                else if(!minus && Take("null"))values.Add(Empty());
                else Fail("Use a literal default, such as count = 3.");
            } else if(values.Count>0) Fail("Put required parameters before optional ones.");
            return id;
        });
        if(names.Distinct().Count()!=names.Count)Fail("Choose distinct parameter names.");
        if(owner!=null)defaults[owner]=values;
        return names;
    }
    string[] Fields(){
        Lines(); Need("{"); Lines();
        var names=new List<string>();
        while(!Take("}")){
            var name=Name();
            if(names.Contains(name)) Fail("Repeated field "+name);
            names.Add(name);
            if(!Take(",") && !End) Fail("Separate fields with commas or new lines.");
            Lines();
        }
        return names.ToArray();
    }
    void Dots(){
        for(int i=tokens.Count-3;i>0;i--){
            if(tokens[i].Word!="." || tokens[i].Space || !Regex.IsMatch(tokens[i+1].Word,@"^[a-zA-Z_]\w*$"))continue;
            var t=tokens[i];var field=tokens[i+1];
            t.Word="["; tokens[i]=t;
            field.Word="\""+field.Word+"\"";tokens[i+1]=field;
            t.Word="]";tokens.Insert(i+2,t);
        }
    }
    E Interpolate(){
        Token original=tokens[pos];string text=StringValue(Word);pos++;
        if(!text.Contains("{"))return E.Constant(text);
        var parts=new List<E>();int last=0;
        foreach(Match m in Regex.Matches(text,@"(?<!\{)\{([a-zA-Z_][^{}\r\n""]*)\}")){
            parts.Add(E.Constant(text.Substring(last,m.Index-last).Replace("{{","{").Replace("}}","}")));
            var sub=new List<Token>();
            foreach(Match part in lexer.Value.Matches(m.Groups[1].Value)){
                if(String.IsNullOrWhiteSpace(part.Value))continue;
                sub.Add(new Token{Word=part.Value,Line=original.Line,Offset=original.Offset+m.Index+2+part.Index});
            }
            sub.Add(new Token{Word="",Line=original.Line});
            sub.Add(new Token{Word="",Line=original.Line});
            var saved=tokens;int cursor=pos;
            tokens=sub;pos=0;
            try{
                Dots();
                parts.Add(Call("Format",Box(Expr())));
                if(Word!="")Fail("Check this expression inside the message.");
            }finally{tokens=saved;pos=cursor;}
            last=m.Index+m.Length;
        }
        if(last==0)return E.Constant(text.Replace("{{","{").Replace("}}","}"));
        parts.Add(E.Constant(text.Substring(last).Replace("{{","{").Replace("}}","}")));
        return E.Call(typeof(string).GetMethod("Concat",new[]{typeof(string[])}),E.NewArrayInit(typeof(string),parts));
    }
    E MatchValue(){
        var v=E.Variable(typeof(object));
        E input=Box(Expr());Lines();Need("{");Lines();
        var tests=new List<E>();var blocks=new List<E>();
        E rest=E.Empty();
        while(Word!="}"){
            if(Take("else")){rest=Block();Lines();break;}
            Take("case");
            tests.Add(E.Call(typeof(object),"Equals",null,v,Box(Expr())));
            blocks.Add(Block());Lines();
        }
        Need("}");
        for(int i=blocks.Count-1;i>=0;i--)rest=E.IfThenElse(tests[i],blocks[i],rest);
        return E.Block(new[]{v},E.Assign(v,input),rest);
    }
    E Unpack(bool locked){
        var names=new List<string>();
        do{names.Add(Name());}while(Take(","));
        Take("=");
        var tmp=E.Variable(typeof(object));
        var lines=new List<E>{E.Assign(tmp,Box(Expr()))};
        for(int i=0;i<names.Count;i++){
            var prev=Find(names[i]);
            var value=Method("ReadAt",tmp,Box(E.Constant((double)i)));
            lines.Add(prev==null||locked?Declare(names[i],value,locked):Assign(prev,value));
        }
        return E.Block(new[]{tmp},lines);
    }
}
sealed partial class Runtime {
    public Action<int,string[],object[]> Watch {get;set;}
    public Action<int> Profile {get;set;}
    public void Probe(int line,string[] names,object[] values){Poll();Watch(line,names,values);}
    public void Hit(int line){Profile(line);}
    public static object Typed(string kind,object val){
        if(kind==null)return val;
        if(kind=="int"){Whole(Num(val));return val;}
        if(kind=="bool" ? val is bool : Kind(val)==kind)return val;
        throw new Exception("Expected "+kind+", received "+Kind(val)+".");
    }
    public static object Record(string[] names,object[] data,bool locked){
        var map=new Dictionary<string,Slot>();
        for(int i=0;i<names.Length;i++)map.Add(names[i],new Slot(locked?names[i]:data[i],locked));
        return map;
    }
    public readonly Dictionary<string,Func<Runtime,object[],object>> Workers=new Dictionary<string,Func<Runtime,object[],object>>();
    public sealed class Job {
        public Task<object> Task;
        public StringBuilder Output=new StringBuilder();
    }
    CancellationTokenSource jobs;
    public object StartJob(string name,object[] args){
        if(args.Any(x=>x is Values || x is Dictionary<string,Slot> || x is Slot || x is Job))
            throw new Exception("Pass numbers, text or booleans to async functions.");
        if(jobs==null)jobs=CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var job=new Job();
        var local=new Runtime(s=>job.Output.Append(s),()=>{throw new Exception("Use input on the main thread.");});
        local.Cancel=jobs.Token;local.baseFolder=baseFolder;
        var run=Workers[name];
        job.Task=Task.Run(()=>{try{return run(local,args);}finally{local.FinishWindows();local.FinishSound();}},local.Cancel);
        return job;
    }
    public object AwaitJob(object value){
        var job=value as Job;
        if(job==null)throw new Exception("Use await with the result of an async function.");
        var answer=job.Task.GetAwaiter().GetResult();
        Write(job.Output.ToString());job.Output.Clear();
        return answer;
    }
    public void FinishJobs(){if(jobs!=null){jobs.Cancel();jobs.Dispose();jobs=null;}}
}

