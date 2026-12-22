using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Runtime.CompilerServices;

sealed class Slot {
    public object Value;
    public readonly bool Fixed;
    public Slot(object value, bool locked) { Value = value; Fixed = locked; }
    readonly string type;
    public Slot(object value,bool locked,string kind){type=kind;Value=Runtime.Typed(kind,value);Fixed=locked;}
    public void Set(object value) {
        if (Fixed) throw new Exception("Cannot change a ct value.");
        Value = Runtime.Typed(type,value);
    }
}

static class Resources {
    public static Stream Open(string name) {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
    }
    public static string Read(string name) {
        using (var reader = new StreamReader(Open(name))) return reader.ReadToEnd().Replace("\r\n","\n");
    }
}

sealed partial class Runtime {
    public readonly Action<string> Write;
    public readonly Func<string> Read;
    public CancellationToken Cancel;
    public int Line;
    public Action Flush = delegate {};
    int depth;
    readonly Random random = new Random();
    public readonly Dictionary<string,Func<object[],object>> Functions = new Dictionary<string,Func<object[],object>>();
    // Most scripts use only statements. Defer library metadata until a
    // function or import needs it. Never mutate the shared catalog.
    static class Catalog {
        internal static readonly Dictionary<string,int> Arity=new Dictionary<string,int>();
        internal static readonly Dictionary<string,string> Owners=new Dictionary<string,string>();
        static Catalog() {
            foreach (var row in Resources.Read("libraries.txt").Split('\n')) {
                var fields = row.Split('|');
                foreach (var sig in fields.Skip(2)) {
                    int open=sig.IndexOf('(');
                    string name=sig.Substring(0,open);
                    int arity=sig.Length==open+2 ? 0 : 1;
                    for(int i=open+1;i<sig.Length;i++)if(sig[i]==',')arity++;
                    Arity[name]=arity;
                    Owners[name] = fields[0];
                }
            }
        }
    }
    Dictionary<string,int> localArity;
    public Dictionary<string,int> Arity {get{return localArity??Catalog.Arity;}}
    public Dictionary<string,string> Owners {get{return Catalog.Owners;}}
    public void DeclareFunction(string name,int count){
        if(localArity==null)localArity=new Dictionary<string,int>(Catalog.Arity);
        localArity[name]=count;
    }
    public readonly HashSet<string> Imports = new HashSet<string> { "core" };

    public Runtime(Action<string> output, Func<string> input) {
        Write = output; Read = input;
    }
    static Runtime() {
#if PORTABLE
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Runtime).Assembly,(name,asm,flags)=>{
            if(name!="winsqlite3.dll" || OperatingSystem.IsWindows())return IntPtr.Zero;
            string library=OperatingSystem.IsMacOS()?"/usr/lib/libsqlite3.dylib":"libsqlite3.so.0";
            return System.Runtime.InteropServices.NativeLibrary.Load(library);
        });
#else
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args) {
            if(new AssemblyName(args.Name).Name!="System.Numerics.Vectors") return null;
            using(var data=Resources.Open("System.Numerics.Vectors.dll")) {
                if(data==null) return null;
                using(var buffer=new MemoryStream()) {data.CopyTo(buffer);return Assembly.Load(buffer.ToArray());}
            }
        };
#endif

    }

    public void Poll() { Cancel.ThrowIfCancellationRequested(); }
    // Replace a pure range accumulation only if every intermediate value
    // (including the unhalved product) is exactly representable in binary64.
    public bool TryReduce(ref double total,double start,double end,bool useIndex,double amount,bool subtract) {
        Poll();
        if(start>end) return true;
        const double limit=4503599627370495d;
        double count=end-start+1;
        double bound=useIndex ? Math.Max(Math.Abs(start),Math.Abs(end)) : Math.Abs(amount);
        if(Math.Abs(total)>limit || total!=Math.Truncate(total) ||
            amount!=Math.Truncate(amount) || count>limit || count*bound>limit) return false;
        double delta=useIndex ? (start+end)*count*0.5 : amount*count;
        total=subtract ? total-delta : total+delta;
        return true;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Finite(double n) {
        if (!(n>=double.MinValue && n<=double.MaxValue)) throw new Exception("Expected a finite number.");
        return n;
    }
    public static double Num(object v) {
        if (!(v is double)) throw new Exception("Expected a number, got "+Kind(v)+".");
        return (double)v;
    }
    public static double Whole(double n) {
        if (Math.Truncate(n) != n || Math.Abs(n) > 9007199254740991d) throw new Exception("Expected a whole number in range.");
        return n;
    }
    public static double Step(double n) {
        if (n == 0) throw new Exception("Range step cannot be zero.");
        return Whole(n);
    }
    public static double Divide(double a,double b) {
        if (b == 0) throw new Exception("Cannot divide by zero.");
        return Finite(a/b);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double a,double b) {
        if (b == 0) throw new Exception("Cannot divide by zero.");
        if (a == (int)a && b == (int)b && b != -1) return (int)a % (int)b;
        return a % b;
    }
    public static bool Truth(object v) {
        if (v == null) return false;
        if (v is double) return (double)v != 0;
        if (v is bool) return (bool)v;
        return !(v is string) || ((string)v).Length > 0;
    }
    public static object Add(object a,object b) {
        if (a is string || b is string) return Format(a)+Format(b);
        return Finite(Num(a)+Num(b));
    }
    public static int Compare(object a,object b) {
        if (a is string && b is string) return String.CompareOrdinal((string)a,(string)b);
        return Num(a).CompareTo(Num(b));
    }
    public static Slot Pointer(object v) {
        if (!(v is Slot)) throw new Exception("Expected a pointer. Use &name to create one.");
        return (Slot)v;
    }
    public static Values ListOf(object v) {
        if (!(v is Values)) throw new Exception("Expected a list.");
        return (Values)v;
    }
    public static void Raise(object value) {
        var error=new Exception(Format(value));
        error.Data["raised"]=true;
        throw error;
    }
    // Keep a cursor into the last immutable string. Walking it by character
    // in either direction no longer scans the whole prefix for each index.
    string indexedText;
    int charIndex,charOffset;
    public Slot At(object v,object key) {
        if (v is Dictionary<string,Slot>) {
            Slot cell;
            if (!Map(v).TryGetValue(Text(key),out cell)) throw new Exception("Missing key "+key+". Use put to add it.");
            return cell;
        }
        double index=Num(key);
        if (v is string) {
            string s=(string)v;
            int goal=checked((int)Whole(index));
            if(goal<0 || goal>=s.Length) throw new Exception("Index outside the text.");
            if(!Object.ReferenceEquals(s,indexedText) || goal<charIndex/2) {
                indexedText=s; charIndex=charOffset=0;
            }
            while(charIndex>goal) {
                if((charIndex&16383)==0) Poll();
                charOffset--;
                if(charOffset>0 && char.IsSurrogatePair(s,charOffset-1)) charOffset--;
                charIndex--;
            }
            while(charIndex<goal && charOffset<s.Length) {
                if((charIndex&16383)==0) Poll();
                charOffset+=char.IsSurrogatePair(s,charOffset) ? 2 : 1;
                charIndex++;
            }
            if(charOffset>=s.Length) throw new Exception("Index outside the text.");
            return new Slot(s.Substring(charOffset,char.IsSurrogatePair(s,charOffset) ? 2 : 1),true);
        }
        var items = ListOf(v);
        if (index < 0 || index >= items.Count) throw new Exception("Index "+index+" is outside this list of length "+items.Count+".");
        return items.Cells()[(int)Whole(index)];
    }
    public static Slot[] Snapshot(object v) { if (v is string) return Characters(Text(v)).Select(ch=>new Slot(ch,true)).ToArray();
        if (v is Dictionary<string,Slot>) return Map(v).Keys.Select(k=>new Slot(k,true)).ToArray();
        return ListOf(v).Cells().ToArray(); }
    public static Values Make(object[] items) {
        if(items.Length==0)return new Values();
        var list=items[0] is double ? new Values(items.Length) : Values.Mixed(items.Length);
        foreach(var v in items) list.Add(v);
        return list; }
    public static string Format(object v) {
        if (v is Job)return "<task>";
        if (v == null) return "null";
        if (v is bool) return (bool)v ? "true" : "false";
        if (v is double) return ((double)v).ToString("R",CultureInfo.InvariantCulture);
        if (v is Slot) return "<pointer>";
        if (v is Dictionary<string,Slot>) return "{"+String.Join(", ",Map(v).Keys)+"}";
        if (!(v is Values)) return (string)v;
        var result = new StringBuilder();
        AppendList((Values)v,result,new HashSet<Values>());
        return result.ToString();
    }
    static void AppendList(Values list,StringBuilder result,HashSet<Values> seen) {
        if (!seen.Add(list)) { result.Append("[...]"); return; }
        if (seen.Count>200) throw new Exception("List nesting is too deep.");
        result.Append('[');
        for (int i=0;i<list.Count;i++) {
            if (i>0) result.Append(", ");
            object v = list.Read(i);
            if (v is Values) AppendList((Values)v,result,seen);
            else result.Append(Format(v));

        }
        seen.Remove(list);
        result.Append(']');
    }
    public void Print(object value) { Write(Format(value)); }
    public bool Prime(double n) {
        Whole(n);
        if (n<2 || n%2==0) return n==2;
        long value = (long)n;
        for (long d=3;d*d<=value;d+=2) {
            if (value%d==0) return false;
            if ((d&16383)==1) Poll();
        }
        return true;
    }
    static string Text(object v) {
        if (!(v is string)) throw new Exception("Expected text.");
        return (string)v;
    }
    static int Index(double v,int length) {
        Whole(v);
        return (int)Math.Max(0, Math.Min(length,v<0 ? length+v : v));
    }
    static string Radix(double n,int radix) {
        long value = (long)Whole(n);
        return (value<0 ? "-" : "") + Convert.ToString(Math.Abs(value),radix);
    }
    string lastText;
    int lastLength;
    public double TextLength(object value) {
        string s=Text(value);
        if(Object.ReferenceEquals(s,lastText)) return lastLength;
        int count=s.Length;
        for(int i=0;i<s.Length;i++) {
            if((i&65535)==0) Poll();
            if(char.IsHighSurrogate(s[i]) && i+1<s.Length && char.IsLowSurrogate(s[i+1])) {
                count--;
            }
        }
        lastText=s;
        return lastLength=count;
    }
    public double Length(object value) {
        if(value is string) return TextLength(value);
        if(value is Dictionary<string,Slot>) return Map(value).Count;
        return ListOf(value).Count;
    }
    public static double Push(object items,object element) {
        var target=ListOf(items);
        return target.Add(element);
    }
    public double Aggregate(object value,string operation) {
        var items=ListOf(value);
        double sum=0;
        for(int i=0;i<items.Count;i++) {
            if((i&16383)==0) Poll();
            sum+=items.Number(i);
        }
        if(operation=="sum") return Finite(sum);
        if(items.Count==0) throw new Exception("Use a nonempty list.");
        double avg=Finite(sum/items.Count);
        if(operation=="mean") return avg;
        double squares=0;
        for(int i=0;i<items.Count;i++) {
            if((i&16383)==0) Poll();
            double diff=items.Number(i)-avg;
            squares+=diff*diff;
        }
        return Finite(squares/items.Count);
    }
    static IEnumerable<string> Characters(string s) {
        for (int i=0;i<s.Length;i++) {
            if (char.IsSurrogatePair(s,i)) { yield return s.Substring(i,2); i++; }
            else yield return s[i].ToString();
        }
    }
    public string FailedFunction;
    public int Caller;
    public object Call(string name,object[] a,int line) {
        Line = line;
        Poll();
        Func<object[],object> fn;
        if (Functions.TryGetValue(name,out fn)) {
            if (depth>=250) throw new Exception("Too many nested calls. Check recursion.");
            string previousFunction=FailedFunction;
            int previousCaller=Caller;
            FailedFunction=name;
            Caller=line;
            depth++;
            try {
                object result=fn(a);
                Line=line;
                FailedFunction=previousFunction;
                Caller=previousCaller;
                return result;
            } finally { depth--; }
        }
        object value = Builtin(name,a);
        if (value is double) Finite((double)value);
        return value;
    }
    object Builtin(string name,object[] a) {
        object first = a.Length>0 ? a[0] : null;
        switch (name) {
            case "inputText": Print(first); return Read();
            case "input":
                Print(first);
                string raw=Read();
                if(raw==null) return null;
                string token=raw.Trim();
                if(token=="true") return true;
                if(token=="false") return false;
                if(token=="null") return null;
                double numeric;
                if(double.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out numeric) &&
                    !double.IsInfinity(numeric) && !double.IsNaN(numeric)) return numeric;
                return raw;
            case "string": return Format(first);
            case "number":
                double parsed;
                if (!double.TryParse(Format(first),NumberStyles.Float,CultureInfo.InvariantCulture,out parsed))
                    throw new Exception("Enter a number.");
                return parsed;
            case "len": return Length(first);
            case "isPrime": return Prime(Num(first));
            case "sqrt": return Math.Sqrt(Num(first));
            case "abs": return Math.Abs(Num(first));
            case "floor": return Math.Floor(Num(first));
            case "ceil": return Math.Ceiling(Num(first));
            case "round": return Math.Floor(Num(first)+0.5);
            case "pow": return Math.Pow(Num(first),Num(a[1]));
            case "min": return Math.Min(Num(first),Num(a[1]));
            case "max": return Math.Max(Num(first),Num(a[1]));
            case "pi": return Math.PI;
            case "sin": return Math.Sin(Num(first));
            case "cos": return Math.Cos(Num(first));
            case "push": return Push(first,a[1]);
            case "pop": case "first": case "last":
                var items=ListOf(first);
                if (items.Count==0) return null;
                object v = items.Read(name=="first" ? 0 : items.Count-1);
                if (name=="pop") items.RemoveAt(items.Count-1);
                return v;
            case "contains": return ListOf(first).Any(c=>Equals(c.Value,a[1]));
            case "reverse": case "sorted":
                return ListOf(first).Reordered(name=="reverse");
            case "slice":
                var seq=ListOf(first);
                int start=Index(Num(a[1]),seq.Count),end=Index(Num(a[2]),seq.Count);
                return seq.Portion(start,end-start);
            case "join": return String.Join(Text(a[1]),ListOf(first).Select(c=>Format(c.Value)));
            case "upper": return Text(first).ToUpperInvariant();
            case "lower": return Text(first).ToLowerInvariant();
            case "trim": return Text(first).Trim();
            case "split": return Make(Text(a[1])=="" ? Characters(Text(first)).ToArray() : Text(first).Split(new[]{Text(a[1])},StringSplitOptions.None));
            case "replace":
                string s = Text(first), from = Text(a[1]), to = Text(a[2]);
                if (from.Length==0) return to + String.Concat(Characters(s).Select(ch=>ch+to));
                return s.Replace(from,to);
            case "startsWith": return Text(first).StartsWith(Text(a[1]),StringComparison.Ordinal);
            case "endsWith": return Text(first).EndsWith(Text(a[1]),StringComparison.Ordinal);
            case "sum": case "mean": case "variance": return Aggregate(first,name);
            case "median":
                var nums=ListOf(first).Select(c=>Num(c.Value)).ToArray();
                if (nums.Length==0) throw new Exception("Use a nonempty list.");
                Array.Sort(nums);
                return (nums[(nums.Length-1)/2]+nums[nums.Length/2])/2;
            case "random": return random.NextDouble();
            case "randomInt":
                double low=Whole(Num(first)), high=Whole(Num(a[1]));
                if (low>high) throw new Exception("Minimum exceeds maximum.");
                return low+Math.Floor(random.NextDouble()*(high-low+1));
            case "choose":
                var choices=ListOf(first);
                if (choices.Count==0) throw new Exception("Choose from a nonempty list.");
                return choices.Read(random.Next(choices.Count));
            case "wait":
                int ms=Int(first);
                if(ms<0) throw new Exception("Use a nonnegative number of milliseconds.");
                Flush();
                if(Cancel.WaitHandle.WaitOne(ms)) Poll();
                return null;
            case "millis": return (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            case "today": return DateTime.Now.ToShortDateString();
            case "clock": return DateTime.Now.ToLongTimeString();
            case "distance":
                double dx=Num(first)-Num(a[2]), dy=Num(a[1])-Num(a[3]);
                return Math.Sqrt(dx*dx+dy*dy);
            case "circleArea": return Math.PI*Num(first)*Num(first);
            case "degrees": return Num(first)*180/Math.PI;
            case "radians": return Num(first)*Math.PI/180;
            case "binary": return Radix(Num(first),2);
            case "hex": return Radix(Num(first),16);
            case "character": return char.ConvertFromUtf32(checked((int)Whole(Num(first))));
            case "code": return Text(first).Length==0 ? null : (object)(double)char.ConvertToUtf32(Text(first),0);
            default:
                if (Owners[name]=="windows" || Owners[name]=="keyboard" || Owners[name]=="graphics" || Owners[name]=="mouse") return WindowCommand(name,a);
                if (Owners[name]=="requests")return WebCall(name,a);
                if (Owners[name]=="files") return FileCommand(name,a);
                if (Owners[name]=="strings") return StringCommand(name,a);
                return Tools(name,a);
        }
    }
}

