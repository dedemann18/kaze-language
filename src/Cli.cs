using System;
using System.IO;
using System.Text;
using System.Threading;
static class Cli {
    [STAThread] static int Main(string[] args){
        if(args.Length==1 && args[0]=="--version"){Console.WriteLine(Release.Title);return 0;}
        if(args.Length==1 && args[0]=="--libraries"){Console.Write(Resources.Read("libraries.txt"));return 0;}
        return Execute(args);
    }
    static int Execute(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        if(Console.IsInputRedirected)Console.InputEncoding=new UTF8Encoding(false);
        var rt=new Runtime(Console.Write,Console.ReadLine);
        string file=null,source="";
        using(var stop=new CancellationTokenSource()){
            rt.Cancel=stop.Token;
            Console.CancelKeyPress+=(s,e)=>{e.Cancel=true;stop.Cancel();};
            try{
                if(args.Length==1&&args[0]=="packages"){Console.WriteLine(String.Join("\n",Project.Installed()));return 0;}
                if(args.Length==2&&args[0]=="install"){Project.Install(args[1]);return 0;}
                if(args.Length==2&&args[0]=="update"){Project.Update(args[1]);return 0;}
                if(args.Length==2&&args[0]=="publish"){Project.Publish(args[1]);return 0;}
                if(args.Length==1 && !args[0].StartsWith("-"))file=args[0];
                if(args.Length==2 && (args[0]=="--run"||args[0]=="--check"))file=args[1];
                if(file==null){
                    Console.WriteLine(Release.Title+"\nRun a program with a file path, or use --check file.kz, --libraries or --version.");
                    return args.Length==0||args[0]=="--help"?0:2;
                }
                rt.SetSource(file);
                source=Project.Expand(File.ReadAllText(file).Replace("\r\n","\n"),file);
                var compiler=new Compiler(rt,source);
                if(args[0]=="--check")compiler.Validate();else compiler.Compile()(rt);
                return 0;
            }catch(OperationCanceledException){return 130;}
            catch(Exception e){
                if(file==null){Console.Error.WriteLine(e.Message);return 1;}
                var d=new Diagnostic(e,rt.Line,file,source);
                Console.Error.WriteLine(d.Location+"\n"+d.Message+"\n"+d.Code+"\n"+d.Marker+"\n"+d.Hint);
                return 1;
            }
        }
    }
}