using System.IO;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

sealed partial class Runtime {
    static Dictionary<string,Slot> Map(object v) {
        var data=v as Dictionary<string,Slot>;
        if (data==null) throw new Exception("Expected a map.");
        return data;
    }
    static object Put(Dictionary<string,Slot> map,string key,object value) {
        Slot existing;
        if (map.TryGetValue(key,out existing)) existing.Set(value);
        else map.Add(key,new Slot(value,false));
        return value;
    }
    static string Kind(object v) {
        if (v==null) return "null";
        if (v is double) return "number";
        if (v is bool) return "boolean";
        if (v is string) return "text";
        if(v is Job)return "task";
        if (v is Values) return "list";
        return v is Slot ? "pointer" : "map";
    }
    static int Int(object v) { return checked((int)Whole(Num(v))); }
    static int Size(object v) {
        int n=Int(v);
        if(n<0 || n>1000000) throw new Exception("Use a size between 0 and 1000000.");
        return n;
    }
    static int Digits(object v) {
        int n=Size(v);
        if(n>15) throw new Exception("Use at most 15 decimal places.");
        return n;
    }
    static string RepeatText(string s,int count) {
        if ((long)s.Length*count>10000000) throw new Exception("Text too long.");
        return String.Concat(Enumerable.Repeat(s,count));
    }
    static double Clamp(double n,double low,double high) {
        if(low>high) throw new Exception("Lower bound exceeds upper bound.");
        return Math.Max(low,Math.Min(n,high));
    }
    static IEnumerable<object> Data(object v) { return ListOf(v).Select(cell=>cell.Value); }
    static Values Numbers(IEnumerable<double> values) {
        return new Values(values.Select(Finite).ToArray());
    }
    public static Values NumericRange(object start,object end) {return Range(Int(start),Int(end));}
    static Values Range(int start,int end) {
        int count=Size(Math.Abs((double)end-start)+1);
        int step=start>end ? -1 : 1;
        var data=new double[count];
        for(int i=0;i<count;i++) data[i]=(double)start+i*step;
        return new Values(data);
    }

    static IEnumerable<double> Pair(object a,object b,Func<double,double,double> op) {
        var left=ListOf(a); var right=ListOf(b);
        if(left.Count!=right.Count) throw new Exception("Use vectors of equal length.");
        for(int i=0;i<left.Count;i++) yield return op(left.Number(i),right.Number(i));
    }
    static string Iso(DateTime day) { return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); }
    static DateTime Day(object v) { return DateTime.ParseExact(Text(v),"yyyy-MM-dd",CultureInfo.InvariantCulture); }
    static string HexColor(object color) {
        if(ListOf(color).Count!=3) throw new Exception("Expected [red, green, blue].");
        return "#"+String.Concat(Data(color).Select(n=>checked((byte)Int(n)).ToString("X2")));
    }
    static Values ReadColor(string text) {
        string hex=text.TrimStart('#');
        if(hex.Length!=6) throw new Exception("Use #RRGGBB.");
        return Numbers(Enumerable.Range(0,3).Select(i=>(double)Convert.ToByte(hex.Substring(i*2,2),16)));
    }
    static double AppendItem(Values items,object value) { return items.Add(value); }
    static object RemoveFirst(Values items) {
        if(items.Count==0) return null;
        object first=items.Read(0);
        items.RemoveAt(0);
        return first;
    }
    static object ClearItems(Values items) { items.Clear(); return null; }
    object Extra(string name,object[] a) {
        object x=a.Length>0 ? a[0] : null;
        object y=a.Length>1 ? a[1] : null;
        switch(name) {
            case "map": return new Dictionary<string,Slot>();
            case "put": return Put(Map(x),Text(y),a[2]);
            case "hasKey": return Map(x).ContainsKey(Text(y));
            case "getOr": return Map(x).ContainsKey(Text(y)) ? Map(x)[Text(y)].Value : a[2];
            case "keys": return Make(Map(x).Keys.ToArray());
            case "values": return Make(Map(x).Values.Select(v=>v.Value).ToArray());
            case "erase": return Map(x).Remove(Text(y));
            case "typeOf": return Kind(x);
            case "isNumber": return x is double;
            case "isText": return x is string;
            case "isList": return x is Values;
            case "isMap": return x is Dictionary<string,Slot>;
            case "isPointer": return x is Slot;
            case "isBoolean": return x is bool;
            case "unique": return Make(Data(x).Distinct().ToArray());
            case "union": return Make(Data(x).Union(Data(y)).ToArray());
            case "intersection": return Make(Data(x).Intersect(Data(y)).ToArray());
            case "difference": return Make(Data(x).Except(Data(y)).ToArray());
            case "subset": return !Data(x).Except(Data(y)).Any();
            case "range": return Range(Int(x),Int(y));
            case "concat": return Make(Data(x).Concat(Data(y)).ToArray());
            case "zip": return Make(Data(x).Zip(Data(y),(l,r)=>(object)Make(new[]{l,r})).ToArray());
            case "flatten": return Make(Data(x).SelectMany(row=>Data(row)).ToArray());
            case "indexOf": return (double)ListOf(x).FindIndex(c=>Equals(c.Value,y));
            case "countOf": return (double)ListOf(x).Count(c=>Equals(c.Value,y));
            case "take": return Make(Data(x).Take(Int(y)).ToArray());
            case "skip": return Make(Data(x).Skip(Int(y)).ToArray());
            case "dot": case "magnitude": case "vectorDistance": return VectorMetric(name,x,y);
            case "vectorAdd": case "vectorSubtract": case "scale": return VectorOp(name,x,y);
            case "tan": return Math.Tan(Num(x));
            case "asin": return Math.Asin(Num(x));
            case "acos": return Math.Acos(Num(x));
            case "atan": return Math.Atan(Num(x));
            case "atan2": return Math.Atan2(Num(x),Num(y));
            case "sinh": return Math.Sinh(Num(x));
            case "cosh": return Math.Cosh(Num(x));
            case "tanh": return Math.Tanh(Num(x));
            case "clamp": return Clamp(Num(x),Num(y),Num(a[2]));
            case "lerp": return Num(x)+(Num(y)-Num(x))*Num(a[2]);
            case "log": return Math.Log(Num(x),Num(y));
            case "ln": return Math.Log(Num(x));
            case "exp": return Math.Exp(Num(x));
            case "sign": return (double)Math.Sign(Num(x));
            case "truncate": return Math.Truncate(Num(x));
            case "square": return Num(x)*Num(x);
            case "celsius": return (Num(x)-32)*5/9;
            case "fahrenheit": return Num(x)*9/5+32;
            case "kelvin": return Num(x)+273.15;
            case "kilometers": return Num(x)*1.609344;
            case "miles": return Num(x)/1.609344;
            case "centimeters": return Num(x)*2.54;
            case "inches": return Num(x)/2.54;
            case "metersPerSecond": return Num(x)/3.6;
            case "kph": return Num(x)*3.6;
            case "fixed": return Num(x).ToString("F"+Digits(y),CultureInfo.InvariantCulture);
            case "percent": return (Num(x)*100).ToString("0.##",CultureInfo.InvariantCulture)+"%";
            case "padLeft": return Text(x).PadLeft(Size(y));
            case "padRight": return Text(x).PadRight(Size(y));
            case "repeatText": return RepeatText(Text(x),Size(y));
            case "titleCase": return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Text(x).ToLowerInvariant());
            case "words": return Make(Text(x).Split((char[])null,StringSplitOptions.RemoveEmptyEntries));
            case "lines": return Make(Text(x).Replace("\r\n","\n").Split('\n'));
            case "includes": return Text(x).Contains(Text(y));
            case "reverseText": return String.Concat(Characters(Text(x)).Reverse());
            case "letters": return Make(Characters(Text(x)).ToArray());
            case "isBlank": return String.IsNullOrWhiteSpace(Text(x));
            case "date": return Iso(new DateTime(Int(x),Int(y),Int(a[2])));
            case "weekday": return Day(x).DayOfWeek.ToString();
            case "addDays": return Iso(Day(x).AddDays(Int(y)));
            case "daysBetween": return (Day(y)-Day(x)).TotalDays;
            case "leapYear": return DateTime.IsLeapYear(Int(x));
            case "daysInMonth": return (double)DateTime.DaysInMonth(Int(x),Int(y));
            case "rgb": return Numbers(a.Select(v=>Clamp(Int(v),0,255)));
            case "toHex": return HexColor(x);
            case "fromHex": return ReadColor(Text(x));
            case "mix": return Numbers(Pair(x,y,(l,r)=>Math.Round(Clamp(l+(r-l)*Num(a[2]),0,255))));
            case "enqueue": return AppendItem(ListOf(x),y);
            case "dequeue": return RemoveFirst(ListOf(x));
            case "peek": return ListOf(x).Count==0 ? null : ListOf(x).Read(0);
            case "empty": return ListOf(x).Count==0;
            case "clear": return ClearItems(ListOf(x));
            case "all": return Data(x).All(Truth);
            case "any": return Data(x).Any(Truth);
            case "none": return !Data(x).Any(Truth);
            case "xor": return Truth(x)!=Truth(y);
            case "select": return Truth(x) ? y : a[2];
            case "otherwise": return x ?? y;
            case "utf8": return Numbers(Encoding.UTF8.GetBytes(Text(x)).Select(b=>(double)b));
            case "fromUtf8": return new UTF8Encoding(false,true).GetString(Data(x).Select(v=>checked((byte)Int(v))).ToArray());
            case "base64": return Convert.ToBase64String(Encoding.UTF8.GetBytes(Text(x)));
            case "unbase64": return new UTF8Encoding(false,true).GetString(Convert.FromBase64String(Text(x)));
            default: throw new Exception("Unknown function "+name+".");
        }
    }
    static string Prefix(string s,int n) {
        return n>=s.Length ? s : s.Substring(0,CharOffset(s,0,n));
    }
    static int CharOffset(string s,int offset,int count) {
        while(count-->0 && offset<s.Length) offset+=char.IsSurrogatePair(s,offset)?2:1;
        return offset;
    }
    static int CharCount(string s,int end) {
        int count=end;
        for(int i=0;i+1<end;i++)if(char.IsSurrogatePair(s,i)){count--;i++;}
        return count;
    }
    static int CountArg(object value) {
        int count=Int(value);
        if(count<0) throw new Exception("Use a nonnegative position or length.");
        return count;
    }
    object StringCommand(string name,object[] a) {
        string s=Text(a[0]);
        string other=a.Length>1 ? a[1] as string : null;
        switch(name) {
            case "textLength": return TextLength(s);
            case "copyText": case "duplicateText": return s;
            case "firstChars": return Prefix(s,CountArg(a[1]));
            case "combineText": return s+Text(a[1]);
            case "appendFirst": return s+Prefix(Text(a[1]),CountArg(a[2]));
            case "compareText": return (double)Math.Sign(String.CompareOrdinal(s,Text(a[1])));
            case "compareIgnoringCase": return (double)Math.Sign(String.Compare(s,Text(a[1]),StringComparison.OrdinalIgnoreCase));
            case "compareFirst":
                int n=CountArg(a[2]);
                return (double)Math.Sign(String.CompareOrdinal(Prefix(s,n),Prefix(Text(a[1]),n)));
            case "findChar": case "findLastChar": case "findText":
                if(name!="findText" && CharCount(Text(a[1]),Text(a[1]).Length)!=1) throw new Exception("Search for one character.");
                int index=name=="findLastChar" ? s.LastIndexOf(other,StringComparison.Ordinal) : s.IndexOf(Text(a[1]),StringComparison.Ordinal);
                return index<0 ? -1d : CharCount(s,index);
            case "partOfText": {
                int start=CharOffset(s,0,CountArg(a[1]));
                return s.Substring(start,CharOffset(s,start,CountArg(a[2]))-start);
            }
            case "flipText": return String.Concat(Characters(s).Reverse());
            case "lowercase": return s.ToLowerInvariant();
            case "uppercase": return s.ToUpperInvariant();
        }
        if(name=="splitOnAny" && other!=null && other.Length==1 && !char.IsSurrogate(other[0]))
            return Make(s.Split(new[]{other[0]},StringSplitOptions.RemoveEmptyEntries));
        var set=new HashSet<string>(Characters(Text(a[1])));
        if(name=="splitOnAny") {
            if(set.Count==0) return Make(new object[]{s});
            return Make(s.Split(set.ToArray(),StringSplitOptions.RemoveEmptyEntries));
        }
        int count=Characters(s).TakeWhile(ch=>set.Contains(ch)==(name=="countLeading")).Count();
        return name=="findAny" && count==Characters(s).Count() ? -1d : count;
    }

    static readonly UTF8Encoding utf8=new UTF8Encoding(false,true);
    string baseFolder;
    public void SetSource(string source) {
        baseFolder=String.IsNullOrEmpty(source) ? null : Path.GetDirectoryName(Path.GetFullPath(source));
    }
    string ResolveFile(string name) {
        if(String.IsNullOrWhiteSpace(name)) throw new Exception("Give a file or folder path.");
        if(Path.DirectorySeparatorChar==47)return Path.GetFullPath(Path.Combine(baseFolder,name));
        name=name.Replace('/','\\');
        if(name.StartsWith(@"\\?\") || name.StartsWith(@"\\.\") ||
           (name.StartsWith(@"\") && !name.StartsWith(@"\\")) ||
           (name.Length>=2 && name[1]==':' && (name.Length<3 || name[2]!='\\')))
            throw new Exception("Use a relative path like notes.txt or a full path like C:/Docs/notes.txt.");
        string path=Path.GetFullPath(Path.Combine(baseFolder,name));
        if(System.Text.RegularExpressions.Regex.IsMatch(path,@"(?i)\\(con|prn|aux|nul|com\d|lpt\d|conin\$|conout\$) *(\.|\\|$)"))
            throw new Exception("Choose a filename that Windows does not reserve for devices.");
        return path;
    }
    object FileCommand(string command,object[] a) {
        Poll();
        if(baseFolder==null)
            baseFolder=Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Kaze","Files")).FullName;
        if(command=="filesFolder") return baseFolder;
        if(command=="listFiles" || command=="listFilesAt") {
            var folder=new DirectoryInfo(command=="listFiles" ? baseFolder : ResolveFile(Text(a[0])));
            return Make(folder.GetFiles().Select(f=>f.Name).OrderBy(n=>n).ToArray());
        }
        string path=ResolveFile(Text(a[0]));
        if(command=="createFolder") { Directory.CreateDirectory(path); return true; }
        Poll();
        switch(command) {
            case "fileExists": return File.Exists(path);
            case "readFile": using(var reader=new StreamReader(path,utf8,true,16384))return reader.ReadToEnd();
            case "readLines": {
                var lines=Values.Mixed(0);
                using(var reader=new StreamReader(path,utf8,true,16384)){
                    string row;
                    while((row=reader.ReadLine())!=null){
                        if((lines.Count&1023)==0)Poll();
                        lines.Add(row);
                    }
                }
                return lines;
            }
            case "fileSize": return (double)new FileInfo(path).Length;
            case "createFile": using(File.Open(path,FileMode.CreateNew,FileAccess.Write)) {} break;
            case "copyFile": File.Copy(path,ResolveFile(Text(a[1])),false); break;
            case "renameFile": File.Move(path,ResolveFile(Text(a[1]))); break;
            case "deleteFile":
                if(!File.Exists(path)) return false;
                File.Delete(path); break;
            case "appendFile": File.AppendAllText(path,Text(a[1]),utf8); break;
            case "writeFile":
                string temp=Path.Combine(Path.GetDirectoryName(path),Path.GetRandomFileName());
                string contents=Text(a[1]);
                var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write);
                try {
                    using(stream)
                    using(var writer=new StreamWriter(stream,utf8,contents.Length>=16384 ? 16384 : 1024)) writer.Write(contents);
                    Poll();
                    if(File.Exists(path)) File.Replace(temp,path,null);
                    else File.Move(temp,path);
                } finally { if(File.Exists(temp)) File.Delete(temp); }
                break;
            default: throw new Exception("Unknown file operation.");
        }
        return true;
    }

}
