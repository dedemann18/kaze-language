using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using E = System.Linq.Expressions.Expression;

sealed partial class Compiler {
    struct Token {
        public string Word;
        public int Offset;
        public int Line;
        public bool Space;
    }
    sealed class Binding {
        public ParameterExpression Local;
        public bool Locked,NativeInt;
        public E Value { get { if(Local.Type==typeof(long))return E.Convert(Local,typeof(double));return Local.Type==typeof(Slot) ? E.Field(Local,"Value") : (E)Local; } }
    }
    sealed class Scope {
        public readonly Dictionary<string,Binding> Names = new Dictionary<string,Binding>();
        public readonly List<ParameterExpression> Locals = new List<ParameterExpression>();
        public ParameterExpression Temp(Type type,string name) {
            var p=E.Variable(type,name);
            Locals.Add(p);
            return p;
        }
    }
    sealed class DynamicRequired : Exception {}
    static readonly Lazy<Regex> lexer = new Lazy<Regex>(()=>new Regex(@"[ \t\r]+|>>[^\n]*|\n|""(?:\\.|[^""\\\n])*""|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?|[A-Za-z_]\w*|[+*/%\-]=|==|!=|<=|>=|&&|\|\||\*\*|."));
    static readonly string[][] ops = {
        new[]{"or","||"},new[]{"and","&&"},new[]{"is","==","!=","="},
        new[]{"<",">","<=",">="},new[]{"+","-"},new[]{"*","/","%","mod"},new[]{"**"}
    };
    static readonly Dictionary<string,int> rank = ops.SelectMany((group,i)=>group.Select(op=>new { op,i })).ToDictionary(x=>x.op,x=>x.i);
    List<Token> tokens = new List<Token>();
    readonly Stack<Scope> scopes = new Stack<Scope>();
    readonly HashSet<string> functions = new HashSet<string>();
    readonly List<int> definitions = new List<int>();
    readonly Runtime runtime;
    readonly ParameterExpression state=E.Parameter(typeof(Runtime),"runtime");
    readonly HashSet<string> dynamicNames=new HashSet<string>();
    readonly HashSet<string> addressed=new HashSet<string>();
    bool boxed,native;
    int pos, nesting;
    LabelTarget exit, next, result;
    string Word { get { return tokens[pos].Word; } }
    int Line { get { return tokens[pos].Line; } }
    Scope Local { get { return scopes.Peek(); } }
    bool End { get { return Word=="" || Word=="\n" || Word=="}"; } }
    public Compiler(Runtime rt,string source) {
        runtime=rt;
        int line=1;
        for (int start=0;start<source.Length;) {
            if ((tokens.Count & 1023)==0) rt.Poll();
            int offset=start;
            char ch=source[start];
            if(ch==' '||ch=='\t'||ch=='\r'){start++;continue;}
            if(ch=='>' && start+1<source.Length && source[start+1]=='>'){
                int end=source.IndexOf('\n',start+2);
                start=end<0?source.Length:end;
                continue;
            }
            // Scan common ASCII tokens without retaining a Match per token.
            // Fall back to the grammar for Unicode identifiers, strings and numbers.
            bool id=ch=='_' || (uint)((ch|32)-'a')<26;
            if(id){
                do {start++;} while(start<source.Length &&
                    (source[start]=='_' || (uint)((source[start]|32)-'a')<26 || (uint)(source[start]-'0')<10));
                if(start<source.Length && source[start]>127)start=offset;
            }else if("\n(){}[],;:".IndexOf(ch)>=0)start++;
            else if(ch>='0' && ch<='9'){
                do{start++;}while(start<source.Length && (uint)(source[start]-'0')<10);
                if(start<source.Length && (source[start]>127 || ".eE".IndexOf(source[start])>=0))start=offset;
            }else if(ch=='"'){
                int end=source.IndexOf('"',start+1);
                if(end>start && source.IndexOf('\\',start+1,end-start-1)<0 &&
                   source.IndexOf('\n',start+1,end-start-1)<0)start=end+1;
            }else if(ch<128 && ch!='.'){
                start++;
                if(start<source.Length && ((source[start]=='=' && "+-*/%=!<>".IndexOf(ch)>=0)
                    || (source[start]==ch && "&|*".IndexOf(ch)>=0)))start++;
            }
            if(start==offset)start+=lexer.Value.Match(source,start).Length;
            if(ch!='\n' && char.IsWhiteSpace(ch))continue;
            string word=ch=='\n' ? "\n" : source.Substring(offset,start-offset);
            tokens.Add(new Token {Word=word,Line=line,Offset=offset,Space=offset>0 && char.IsWhiteSpace(source[offset-1])});
            if(ch=='\n')line++;
        }
        tokens.Add(new Token {Word="",Line=line,Offset=source.Length});
        tokens.Add(new Token {Word="",Line=line,Offset=source.Length});
        Dots();
        for (int i=0;i<tokens.Count-1;i++) {
            if (tokens[i].Word=="&" && (i+2>=tokens.Count || tokens[i+2].Word!="[" || tokens[i+2].Space)) addressed.Add(tokens[i+1].Word);
            if (i>0 && tokens[i-1].Word!="\n") continue;
            pos=i;
            if(Word=="struct" && tokens[i+1].Word!="("){pos++;string rec=Name(); if(records.ContainsKey(rec))Fail("Duplicate structure."); records.Add(rec,Fields());continue;}
            if(Word=="function" && tokens[i+1].Word!="(") Fail("Use fn instead of function.",i,"Example: fn twice(n) { return n * 2 }");
            bool asyncDef=Word=="async" && tokens[i+1].Word=="fn";if(asyncDef)pos++;
            if (Take("+")) {
                if(End) Fail("Add a library name after +.",pos-1,"Example: + math time");
                while(!End) {
                    if(Word.StartsWith("\"")) Fail("Remove quotes around library names.",pos,"Use + math lists. Keep quotes around local files such as + \"helpers.kz\".");
                    string lib=Word;
                    if(!runtime.Owners.ContainsValue(lib)) Fail("Unknown library '"+lib+"'.");
                    runtime.Imports.Add(lib); pos++;
                    if(!End && !tokens[pos].Space) Fail("Separate library names with spaces.",pos,"Example: + math time");
                }
            } else if (Take("fn")) {
                string name=Name();
                if(name=="input") Fail("Use a different function name. input reads a line.",pos-1);
                if (!functions.Add(name)) Fail("Function "+name+" is already defined.");
                if(asyncDef)workers.Add(name);
                var parameters=Parameters(name);runtime.DeclareFunction(name,parameters.Count);Candidate(name,parameters);
            }
        }
        foreach (string name in functions)
            if (runtime.Owners.ContainsKey(name) && runtime.Imports.Contains(runtime.Owners[name]))
                Fail("Function "+name+" is already included.");
    }
    void Fail(string message,int at=-1,string hint=null) {
        var token=tokens[at<0 ? pos : at];
        runtime.Line=token.Line;
        var error=new Exception(message);
        error.Data["offset"]=token.Offset;
        error.Data["length"]=token.Word.Trim().Length;
        if (hint!=null) error.Data["hint"]=hint;
        throw error;
    }
    static string Suggest(string name,IEnumerable<string> options,string fallback) {
        if (name.Length>48) return fallback;
        int best=name.Length<5 ? 2 : 3;
        string match=null;
        foreach (var option in options.Distinct()) {
            if (Math.Abs(option.Length-name.Length)>best) continue;
            var distances=Enumerable.Range(0,name.Length+1).ToArray();
            for(int i=1;i<=option.Length;i++) {
                int previous=distances[0];
                distances[0]=i;
                for(int j=1;j<=name.Length;j++) {
                    int old=distances[j];
                    bool same=Char.ToUpperInvariant(option[i-1])==Char.ToUpperInvariant(name[j-1]);
                    distances[j]=Math.Min(previous+(same ? 0 : 1),1+Math.Min(old,distances[j-1]));
                    previous=old;
                }
            }
            int cost=distances[name.Length];
            if(cost==best) match=null;
            if(cost<best) { best=cost; match=option; }
        }
        return match==null ? fallback : "Did you mean '"+match+"'?";
    }
    bool Take(string word) { if (Word!=word) return false; pos++; return true; }
    void Need(string word) { if (!Take(word)) Fail("Expected '"+word+"' here."); }
    void Lines() { while (Take("\n")) {} }
    string Name() {
        if (Word=="" || !(char.IsLetter(Word[0]) || Word[0]=='_') ||
            Word=="true" || Word=="false" || Word=="endl" || Word=="null" || Word=="not")
            Fail("Expected a name here.");
        return tokens[pos++].Word;
    }
    string StringValue(string word) {
        if (word.Length<2 || word[0]!='"' || word[word.Length-1]!='"') Fail("Close the string with another quote.");
        var s=new StringBuilder();
        for (int i=1;i<word.Length-1;i++) {
            if (word[i]!='\\') { s.Append(word[i]); continue; }
            char escape=word[++i];
            int k="nrtbf\\/\"".IndexOf(escape);
            if (k>=0) s.Append("\n\r\t\b\f\\/\""[k]);
            else if (escape=='u' && i+4<word.Length-1) {
                s.Append((char)ushort.Parse(word.Substring(i+1,4),NumberStyles.HexNumber)); i+=4;
            } else Fail("Unknown string escape.");
        }
        return s.ToString();
    }
    List<T> Series<T>(string end,Func<T> parse) {
        int opening=pos-1;
        var items=new List<T>();
        Lines();
        while (!Take(end)) {
            if (Word=="" || Word=="}") Fail("Missing '"+end+"'.",opening,"Close this '"+tokens[opening].Word+"' with '"+end+"'.");
            int before=Line;
            items.Add(parse()); Lines();
            if (Take(end)) break;
            if (Word!="," && (End || before!=Line || Word=="]" || Word==")"))
                Fail("Missing '"+end+"'.",opening,"Close this '"+tokens[opening].Word+"' with '"+end+"'.");
            Need(","); Lines();
        }
        return items;
    }

    static E Box(E e) { return e.Type==typeof(object) ? e : E.Convert(e,typeof(object)); }
    static E Call(string name,params E[] args) { return E.Call(typeof(Runtime),name,null,args); }
    E Method(string name,params E[] args) { return E.Call(state,name,null,args); }
    static E Number(E e) { return e.Type==typeof(double) ? e : Call("Num",Box(e)); }
    static E Bool(E e) { return e.Type==typeof(bool) ? e : Call("Truth",Box(e)); }
    static E ArrayOf(List<E> values) { return E.NewArrayInit(typeof(object),values.Select(Box)); }
    E At(E source,E index) { return Method("At",Box(source),Box(index)); }
    static E Empty() { return E.Constant(null,typeof(object)); }
    E Mark(int line) { return E.Assign(E.Field(state,"Line"),E.Constant(line)); }
    Binding Find(string name) {
        Binding found;
        foreach (var scope in scopes) if (scope.Names.TryGetValue(name,out found)) return found;
        return null;
    }
    Binding Require(string name) {
        Binding b=Find(name);
        if (b==null) Fail("Unknown variable '"+name+"'.",pos-1,
            Suggest(name,scopes.SelectMany(s=>s.Names.Keys),"Give it a value first, for example:\nset "+name+" 0"));
        return b;
    }
    E Declare(string name,E value,bool locked,string type=null) {
        if (Local.Names.ContainsKey(name)) Fail(name+" already exists here.");
        E initial=dynamicNames.Contains(name) ? Box(value) : value;
        if(native && type=="int")initial=Call("Whole",Number(value));
        else if(type=="int" && !boxed && !native && !addressed.Contains(name))initial=E.Convert(Call("Whole",Number(value)),typeof(long));
        else if(type!=null)initial=E.New(typeof(Slot).GetConstructor(new[]{typeof(object),typeof(bool),typeof(string)}),Box(value),E.Constant(locked),E.Constant(type));
        else if (boxed || addressed.Contains(name)) initial=E.New(typeof(Slot).GetConstructor(new[]{typeof(object),typeof(bool)}),Box(value),E.Constant(locked));
        var b=new Binding {Local=Local.Temp(initial.Type,name),Locked=locked,NativeInt=native && type=="int"};
        Local.Names.Add(name,b);
        return E.Assign(b.Local,initial);
    }
    E Assign(Binding b,E value) {
        CounterMods counter;
        if(counters.TryGetValue(b.Local,out counter))counter.Written=true;
        if (b.Locked) return E.Throw(E.New(typeof(Exception).GetConstructor(new[]{typeof(string)}),E.Constant("Cannot change a ct value.")));
        if(b.NativeInt)return E.Assign(b.Local,Call("Whole",Number(value)));
        if(b.Local.Type==typeof(long))return E.Assign(b.Local,E.Convert(Call("Whole",Number(value)),typeof(long)));
        if (b.Local.Type==typeof(Slot)) return E.Call(b.Local,"Set",null,Box(value));
        if (b.Local.Type==typeof(object)) value=Box(value);
        if (b.Local.Type!=value.Type) { dynamicNames.Add(b.Local.Name); throw new DynamicRequired(); }
        return E.Assign(b.Local,value);
    }
    E Ref() {
        if (Take("*")) return Call("Pointer",Box(Atom()));
        string name=Name();
        var binding=Require(name);
        if (Word!="[" || tokens[pos].Space) {
            if (binding.Local.Type!=typeof(Slot)) throw new DynamicRequired();
            return binding.Local;
        }
        E value=binding.Value;
        while (true) {
            Need("[");
            E cell=At(value,Expr()); Need("]");
            if (Word!="[" || tokens[pos].Space) return cell;
            value=E.Field(cell,"Value");
        }
    }
    E Invoke(string name,int line) {
        int at=pos-2;
        if(name=="input" && !functions.Contains(name)) Fail("Use input followed by a variable.",at,"Example: input age \"Age? \"");
        var args=Series(")",()=>Expr());
        if(name=="put" && args.Count==2 && !functions.Contains(name) && runtime.Imports.Contains("requests"))name="putJson";
        if(records.ContainsKey(name)){
            if(args.Count!=records[name].Length)Fail("Expected fields: "+String.Join(", ",records[name]),at);
            return Call("Record",E.Constant(records[name]),ArrayOf(args),E.Constant(false));
        }
        if(worker && functions.Contains(name))Fail("Async functions must be self-contained.",at);
        if (!functions.Contains(name)) {
            if(name=="sleep") Fail("sleep() was removed.",at,"Use wait(milliseconds) with + time.");
            string lib;
            if (!runtime.Owners.TryGetValue(name,out lib)) Fail("Unknown function '"+name+"'.",at,
                Suggest(name,runtime.Arity.Keys,"Check the name or define the function first."));
            if (!runtime.Imports.Contains(lib)) Fail(name+"() needs the "+lib+" library.",at,"Add this at the top of your file:\n+ "+lib);
        }
        int required=runtime.Arity[name];
        if(defaults.ContainsKey(name) && args.Count<required && required-args.Count<=defaults[name].Count) args.AddRange(defaults[name].Skip(defaults[name].Count-required+args.Count));
        if (args.Count!=required) Fail(name+"() needs "+required+(required==1 ? " argument" : " arguments")+". You gave it "+args.Count+".",at,
            required==0 ? "Leave the parentheses empty." : "Check the values between the parentheses.");
        if (!functions.Contains(name)) {
            // Typed calls avoid allocating an object array and boxing every
            // result. Preserve argument evaluation order for dynamic inputs.
            if(name=="isPrime") return Method("Prime",Number(args[0]));
            if(name=="len" || name=="textLength") return Method(name=="len" ? "Length" : "TextLength",Box(args[0]));
            if(name=="sum" || name=="mean" || name=="variance")
                return Method("Aggregate",Box(args[0]),E.Constant(name));
            if(name=="push" && args[0].Type==typeof(Values) && args[1].Type==typeof(double)) return Call("PushNumber",args[0],args[1]);
            if(name=="push") return Call("Push",Box(args[0]),Box(args[1]));
            if(name=="range") return Call("NumericRange",Box(args[0]),Box(args[1]));
            if(name=="vectorAdd" || name=="vectorSubtract" || name=="scale")
                return Method("VectorOp",E.Constant(name),Box(args[0]),Box(args[1]));
            if(name=="dot" || name=="magnitude" || name=="vectorDistance")
                return Method("VectorMetric",E.Constant(name),Box(args[0]),args.Count==2 ? Box(args[1]) : Empty());
            if(name=="pi") return E.Constant(Math.PI);
            string method;
            if(mathMethods.TryGetValue(name,out method) && (args.Count==1 || args.All(a=>a.Type==typeof(double)))) {
                var inputs=args.Select(Number).ToArray();
                return Checked(E.Call(typeof(Math).GetMethod(method,inputs.Select(x=>x.Type).ToArray()),inputs));
            }
        }
        if(!native && small.ContainsKey(name) && args[0].Type==typeof(double)){
            var op=small[name];var param=E.Variable(typeof(double));
            E right=op[1]=="" ? (E)param : E.Constant(double.Parse(op[1],CultureInfo.InvariantCulture));
            return E.Block(new[]{param},E.Assign(param,args[0]),Binary(op[0],param,right));
        }
        if(workers.Contains(name))return Method("StartJob",E.Constant(name),ArrayOf(args));
        E invocation=Method("Call",E.Constant(name),ArrayOf(args),E.Constant(line));
        return native && functions.Contains(name) ? E.Convert(invocation,typeof(double)) : invocation;
    }
    static readonly Dictionary<string,string> mathMethods=new Dictionary<string,string> {
        {"sqrt","Sqrt"},{"abs","Abs"},{"min","Min"},{"max","Max"},{"floor","Floor"},{"ceil","Ceiling"},
        {"sin","Sin"},{"cos","Cos"},{"tan","Tan"},{"asin","Asin"},{"acos","Acos"},{"atan","Atan"},
        {"sinh","Sinh"},{"cosh","Cosh"},{"tanh","Tanh"},{"pow","Pow"},{"truncate","Truncate"},
        {"exp","Exp"},{"ln","Log"}
    };
    void Enter() { if (++nesting>160) Fail("Too many nested expressions or blocks."); }
    E Atom() {
        Enter();
        if (End) Fail("Missing value.",pos,"Add a value or expression here.");
        E value;
        string word=Word;
        double number;
        if(Take("await"))value=Method("AwaitJob",Box(Atom()));
        else if (Take("(")) { value=Expr(); Need(")"); }
        else if (Take("[")) {
            var elements=Series("]",()=>Expr());
            if(!native && elements.Count>0 && elements.All(x=>x.Type==typeof(double)))
                value=E.New(typeof(Values).GetConstructor(new[]{typeof(double[])}),E.NewArrayInit(typeof(double),elements));
            else value=Call("Make",ArrayOf(elements));
        }
        else if (Take("&")) value=Box(Ref());
        else if (Take("*")) value=E.Field(Call("Pointer",Box(Atom())),"Value");
        else if (Take("!") || Take("not")) value=E.Not(Bool(Atom()));
        else if (Take("-")) value=E.Negate(Number(Atom()));
        else if (Take("+")) value=Number(Atom());
        else if (Take("true") || Take("false")) value=E.Constant(word=="true");
        else if (Take("null")) value=Empty();
        else if (Take("endl")) value=E.Constant("\n");
        else if (word.StartsWith("\"")) { value=Interpolate(); }
        else if (double.TryParse(word,NumberStyles.Float,CultureInfo.InvariantCulture,out number)) {
            value=E.Constant(Runtime.Finite(number)); pos++;
        } else {
            int line=Line;
            string name=Name();
            value=Take("(") ? Invoke(name,line) : Require(name).Value;
        }
        while (!tokens[pos].Space && Take("[")) {
            E index=Expr();
            value=native && value.Type==typeof(Values) ? E.Call(value,"Number",null,Call("ListIndex",value,Number(index))) : Method("ReadAt",Box(value),Box(index));
            Need("]");
        }
        nesting--;
        return value;
    }
    E Expr(int minimum=0,bool printing=false) {
        Enter();
        E left=Atom();
        int priority;
        int count=0;
        while (rank.TryGetValue(Word,out priority) && priority>=minimum) {
            if (++count>300) Fail("Split this expression across multiple instructions.");
            if (printing && left.Type==typeof(string) && tokens[pos].Space &&
                (Word=="*" || Word=="-" || Word=="+") && !tokens[pos+1].Space) break;
            string op=tokens[pos++].Word;
            E right=Expr(priority+(op=="**" ? 0 : 1));
            left=Binary(op,left,right);
        }
        nesting--;
        return left;
    }
    readonly Dictionary<E,BinaryExpression> arithmetic=new Dictionary<E,BinaryExpression>();
    E Checked(E expression) {
        var op=expression as BinaryExpression;
        if(op!=null && op.Left is ConstantExpression && op.Right is ConstantExpression){
            double a=(double)((ConstantExpression)op.Left).Value,b=(double)((ConstantExpression)op.Right).Value;
            double answer=op.NodeType==ExpressionType.Add?a+b:op.NodeType==ExpressionType.Subtract?a-b:a*b;
            if(!double.IsInfinity(answer) && !double.IsNaN(answer))return E.Constant(answer);
        }
        if(native) return Call("Finite",expression);
        // Adding a small literal to a finite local cannot overflow binary64.
        if(op!=null && op.Left is ParameterExpression && op.Right is ConstantExpression &&
           (op.NodeType==ExpressionType.Add || op.NodeType==ExpressionType.Subtract) &&
           Math.Abs((double)((ConstantExpression)op.Right).Value)<=9007199254740991d){
            arithmetic[op]=op;
            return op;
        }
        var n=E.Variable(typeof(double));
        var magnitude=E.Call(typeof(Math),"Abs",null,n);
        var check=E.Block(new[]{n},E.Assign(n,expression),
            E.Condition(E.LessThanOrEqual(magnitude,E.Constant(double.MaxValue)),n,Call("Finite",n)));
        if(expression.NodeType==ExpressionType.Add || expression.NodeType==ExpressionType.Subtract)
            arithmetic[check]=(BinaryExpression)expression;
        return check;
    }
    // Keep integer remainders in the loop. Evaluate each operand exactly once.
    readonly Dictionary<E,E[]> remainders=new Dictionary<E,E[]>();
    // Only immutable unit-step counters with checked literal bounds can
    // skip the conversion guard. The body may reassign the loop variable,
    // including inside a nested loop, so decide after parsing the whole body.
    sealed class CounterMods : ExpressionVisitor {
        public readonly Dictionary<E,E> Candidates=new Dictionary<E,E>();
        public bool Written;
        public override E Visit(E node) {
            E replacement;
            if(node!=null && Candidates.TryGetValue(node,out replacement))return replacement;
            return base.Visit(node);
        }
    }
    readonly Dictionary<E,CounterMods> counters=new Dictionary<E,CounterMods>();
    E Remainder(E a,E b) {
        if(b is ConstantExpression && b.Type==typeof(double)){
            double k=(double)((ConstantExpression)b).Value;
            if(k>=1 && k<=int.MaxValue && k==(int)k){
                // The JIT can strength-reduce division by a constant.
                var v=E.Variable(typeof(double));var i=E.Variable(typeof(int));
                E guarded=E.Block(new[]{v,i},E.Assign(v,Number(a)),E.Assign(i,E.Convert(v,typeof(int))),
                    E.Condition(E.Equal(v,E.Convert(i,typeof(double))),E.Convert(E.Modulo(i,E.Constant((int)k)),typeof(double)),Call("Mod",v,b)));
                CounterMods counter;
                if(counters.TryGetValue(a,out counter))counter.Candidates[guarded]=
                    E.Convert(E.Modulo(E.Convert(a,typeof(int)),E.Constant((int)k)),typeof(double));
                return guarded;
            }
        }
        var left=E.Variable(typeof(double));
        var right=E.Variable(typeof(double));
        var x=E.Variable(typeof(int));
        var y=E.Variable(typeof(int));
        E exact=E.AndAlso(E.Equal(left,E.Convert(x,typeof(double))),E.Equal(right,E.Convert(y,typeof(double))));
        E positive=E.GreaterThan(y,E.Constant(0));
        E value=E.Block(new[]{left,right,x,y},
            E.Assign(left,Number(a)),E.Assign(right,Number(b)),
            E.Assign(x,E.Convert(left,typeof(int))),E.Assign(y,E.Convert(right,typeof(int))),
            E.Condition(E.AndAlso(positive,exact),E.Convert(E.Modulo(x,y),typeof(double)),Call("Mod",left,right)));
        if(a is ParameterExpression && b is ParameterExpression && a.Type==typeof(double) && b.Type==typeof(double))
            remainders[value]=new[]{a,b};
        return value;
    }
    E Binary(string op,E a,E b) {
        if(!native && (op=="+" || op=="-") && a.NodeType==ExpressionType.Convert && ((UnaryExpression)a).Operand.Type==typeof(long)){
            E rhs=null;
            if(b.NodeType==ExpressionType.Convert && ((UnaryExpression)b).Operand.Type==typeof(long))rhs=((UnaryExpression)b).Operand;
            if(b is ConstantExpression && b.Type==typeof(double)){double k=(double)((ConstantExpression)b).Value;if(k==Math.Truncate(k)&&Math.Abs(k)<9007199254740992d)rhs=E.Constant((long)k);}
            if(rhs!=null){E lhs=((UnaryExpression)a).Operand;return E.Convert(op=="+"?E.Add(lhs,rhs):E.Subtract(lhs,rhs),typeof(double));}
        }
        bool numeric=a.Type==typeof(double) && b.Type==typeof(double);
        switch (op) {
            case "or": case "||": return E.OrElse(Bool(a),Bool(b));
            case "and": case "&&": return E.AndAlso(Bool(a),Bool(b));
            case "is": case "=": case "==": case "!=":
                E[] operands;
                if(numeric && b is ConstantExpression && (double)((ConstantExpression)b).Value==0 && remainders.TryGetValue(a,out operands)){
                    var x=E.Variable(typeof(int));var y=E.Variable(typeof(int));
                    E left=operands[0],right=operands[1];
                    E exact=E.AndAlso(E.GreaterThan(y,E.Constant(0)),E.AndAlso(
                        E.Equal(left,E.Convert(x,typeof(double))),E.Equal(right,E.Convert(y,typeof(double)))));
                    E multiple=E.Block(new[]{x,y},E.Assign(x,E.Convert(left,typeof(int))),
                        E.Assign(y,E.Convert(right,typeof(int))),E.Condition(exact,
                        E.Equal(E.Modulo(x,y),E.Constant(0)),E.Equal(Call("Mod",left,right),E.Constant(0d))));
                    return op=="!=" ? (E)E.Not(multiple) : multiple;
                }
                E same=numeric ? E.Equal(a,b) : (E)E.Call(typeof(object),"Equals",null,Box(a),Box(b));
                return op=="!=" ? (E)E.Not(same) : same;
            case "+": return numeric ? Checked(E.Add(a,b)) : Call("Add",Box(a),Box(b));
            case "-": return Checked(E.Subtract(Number(a),Number(b)));
            case "*": return Checked(E.Multiply(Number(a),Number(b)));
            case "/": return Call("Divide",Number(a),Number(b));
            case "%": case "mod": return native ? Call("Mod",Number(a),Number(b)) : Remainder(a,b);
            case "**": return Call("Finite",E.Power(Number(a),Number(b)));
        }
        if (!numeric) { a=Call("Compare",Box(a),Box(b)); b=E.Constant(0); }
        switch (op) {
            case "<": return E.LessThan(a,b);
            case "<=": return E.LessThanOrEqual(a,b);
            case ">": return E.GreaterThan(a,b);
            default: return E.GreaterThanOrEqual(a,b);
        }
    }
    E Set() {
        if(Word=="constant" && tokens[pos+1].Word!="=") Fail("Use set ct instead of set constant.",pos,"Example: set ct limit 10");
        bool locked=Take("ct");
        if (Word=="*" || (tokens[pos+1].Word=="[" && !tokens[pos+1].Space)) {
            if (locked) Fail("A ct value needs a name.");
            E cell=Ref(); Take("=");
            E right=Expr();
            var at=cell as MethodCallExpression;
            // A plain local or literal on the right cannot change the collection.
            // For a call, capture the cell before evaluating any side effects.
            if(at!=null && at.Method.Name=="At" && (right is ConstantExpression || right is ParameterExpression))
                return Method("StoreAt",at.Arguments[0],at.Arguments[1],Box(right));
            return E.Call(cell,"Set",null,Box(right));
        }
        if(tokens[pos+1].Word==",")return Unpack(locked);
        string name=Name();
        string type=null;
        if(Find(name)==null && types.Contains(Word) && Find(Word)==null && tokens[pos+1].Word!="(" && tokens[pos+1].Word!="}" && tokens[pos+1].Word!="\n" && tokens[pos+1].Word!="")type=tokens[pos++].Word;
        Take("=");
        E value=Expr();
        Binding binding=Find(name);
        return binding==null || locked || type!=null ? Declare(name,value,locked,type) : Assign(binding,value);
    }
    E Condition() {
        Enter();
        E test=Bool(Expr());
        E yes=Block();
        int saved=pos;
        Lines();
        E no=E.Empty();
        if (Take("else")) no=Take("if") ? Condition() : Block();
        else pos=saved;
        nesting--;
        return E.IfThenElse(test,yes,no);
    }
    List<E> RangeBounds() {
        if (Word=="(") Fail("Write the range without parentheses or commas.",pos,"Example: i from 1 10 step 2 { print i endl }");
        var bounds=new List<E> {Number(Atom()),Number(Expr())};
        if (Take("step")) bounds.Add(Number(Expr()));
        return bounds;
    }
    // Only a single assignment to an outer numeric local can be reduced.
    // Never skip side effects, pointer writes, calls or additional statements.
    E Reduction(BlockExpression block,E item,E start,E end) {
        if(boxed || end==null || block.Variables.Count!=0 || block.Expressions.Count!=3) return null;
        var assignment=block.Expressions[1] as BinaryExpression;
        BinaryExpression op;
        if(assignment==null || assignment.NodeType!=ExpressionType.Assign ||
           !(assignment.Left is ParameterExpression) || assignment.Left==item ||
           !arithmetic.TryGetValue(assignment.Right,out op)) return null;
        bool subtract=op.NodeType==ExpressionType.Subtract;
        E target=assignment.Left;
        E term=op.Left==target ? op.Right : (!subtract && op.Right==target ? op.Left : null);
        if(term==null || term==target || (!(term is ParameterExpression) && !(term is ConstantExpression))) return null;
        return Method("TryReduce",target,start,end,E.Constant(term==item),
            term==item ? E.Constant(0d) : term,E.Constant(subtract));
    }
    E Loop(bool isWhile,bool repeat=false) {
        var previousExit=exit; var previousNext=next;
        exit=E.Label(); next=E.Label();
        var setup=new List<E>();
        var body=new List<E>();
        var temps=new Scope();
        E test, increment=E.Empty();
        var iteration=new Scope();
        E first=null,last=null,item=null;
        CounterMods mods=null;
        ParameterExpression source=null;
        if (repeat) {
            var remaining=temps.Temp(typeof(double),"remaining");
            setup.Add(E.Assign(remaining,Call("Whole",Number(Expr()))));
            Take("times");
            test=E.GreaterThan(E.PostDecrementAssign(remaining),E.Constant(0d));
        } else if (isWhile) test=Bool(Expr());
        else {
            string name=Name();
            var index=temps.Temp(typeof(double),"index");
            E value;
            if (Take("in")) {
                var items=temps.Temp(native ? typeof(double[]) : typeof(Slot[]),"items");
                source=temps.Temp(typeof(object),"source");
                setup.Add(E.Assign(source,Box(Expr())));
                setup.Add(E.Assign(items,Call(native ? "NumericSnapshot" : "Snapshot",source)));
                setup.Add(E.Assign(index,E.Constant(0d)));
                test=E.LessThan(index,E.Convert(E.ArrayLength(items),typeof(double)));
                value=E.ArrayIndex(items,E.Convert(index,typeof(int)));
                if(!native) value=E.Field(value,"Value");
                increment=E.PostIncrementAssign(index);
            } else {
                Need("from");
                var bounds=RangeBounds();
                if (bounds.Count<2 || bounds.Count>3) Fail("Use i from 1 10 or i from 10 1 step -1.");
                var end=temps.Temp(typeof(double),"end");
                var step=temps.Temp(typeof(double),"step");
                setup.Add(E.Assign(index,Call("Whole",bounds[0])));
                setup.Add(E.Assign(end,Call("Whole",bounds[1])));
                if(bounds.Count==2) {
                    first=index; last=end;
                    if(!native && bounds.All(v=>v is ConstantExpression &&
                        (double)((ConstantExpression)v).Value>=int.MinValue &&
                        (double)((ConstantExpression)v).Value<=int.MaxValue))mods=new CounterMods();
                    test=E.LessThanOrEqual(index,end);
                    increment=E.PostIncrementAssign(index);
                } else {
                    setup.Add(E.Assign(step,Call("Step",bounds[2])));
                    test=E.Condition(E.GreaterThan(step,E.Constant(0d)),E.LessThanOrEqual(index,end),E.GreaterThanOrEqual(index,end));
                    increment=E.AddAssign(index,step);
                }
                value=index;
            }
            scopes.Push(iteration);
            body.Add(Declare(name,value,false));
            item=iteration.Names[name].Local;
            if(mods!=null)counters[item]=mods;
        }
        int line=Line;
        var block=(BlockExpression)Block();
        if(mods!=null){
            counters.Remove(item);
            if(!mods.Written && mods.Candidates.Count>0)block=(BlockExpression)mods.Visit(block);
        }
        body.Add(block);
        if (!isWhile && !repeat) scopes.Pop();
        // Check for cancellation every 1024 iterations of a tight loop.
        var ticks=temps.Temp(typeof(int),"ticks");
        E poll=native ? E.Empty() : (E)E.IfThen(E.LessThanOrEqual(E.PreDecrementAssign(ticks),E.Constant(0)),E.Block(E.Assign(ticks,E.Constant(1024)),Method("Poll")));
        var loop=E.Loop(E.Block(poll,Mark(line),E.IfThen(E.Not(test),E.Break(exit)),
            E.Block(iteration.Locals,body),E.Label(next),increment,E.Empty()),exit);
        var reduced=native ? null : Reduction(block,item,first,last);
        if(!boxed && block.Variables.Count==0 && block.Expressions.Count==3) {
            var statement=block.Expressions[1];
            var push=statement as MethodCallExpression;
            if(last!=null && push!=null && push.Method.Name=="PushNumber" && push.Arguments[0] is ParameterExpression) {
                E value=push.Arguments[1];
                if(!native && (value is ParameterExpression || value is ConstantExpression))
                    reduced=E.Call(push.Arguments[0],"AppendRange",null,state,first,last,
                        E.Constant(value==item),value==item ? E.Constant(0d) : value);
                else setup.Add(E.Call(push.Arguments[0],"Reserve",null,E.Add(E.Subtract(last,first),E.Constant(1d))));
            }
            var assign=statement as BinaryExpression;
            var add=assign==null ? null : assign.Right as MethodCallExpression;
            if(source!=null && assign!=null && assign.NodeType==ExpressionType.Assign && assign.Left is ParameterExpression &&
               assign.Left!=item && add!=null && add.Method.Name=="Add" && add.Arguments[0]==assign.Left && add.Arguments[1]==item) {
                int origin=(int)((ConstantExpression)((BinaryExpression)block.Expressions[0]).Right).Value;
                var fast=Method("FoldNumbers",source,assign.Left,E.Constant(origin));
                var fallback=E.Block(setup[1],setup[2],loop);
                setup.RemoveRange(1,2);
                setup.Add(E.IfThen(E.Not(fast),fallback));
            } else setup.Add(reduced==null ? (E)loop : E.IfThen(E.Not(reduced),loop));
        } else setup.Add(loop);
        exit=previousExit; next=previousNext;
        return E.Block(temps.Locals,setup);
    }
    E Statement(bool top) {
        if (Take("+")) {
            if (!top) Fail("Include libraries at the top level.");
            while(!End) pos++; return E.Empty();
        }
        if(Word=="struct" && tokens[pos+1].Word!="("){pos++;Name();Fields();return E.Empty();}
        if(Take("enum")){string id=Name();var fields=Fields();return Declare(id,Call("Record",E.Constant(fields),ArrayOf(new List<E>()),E.Constant(true)),true);}
        if(Take("match"))return MatchValue();
        if(Take("await"))return Method("AwaitJob",Box(Expr()));
        if(tokens[pos+1].Word.Length==2 && tokens[pos+1].Word[1]=='=' && "+-*/%".IndexOf(tokens[pos+1].Word[0])>=0){
            var b=Require(Name());string op=Word.Substring(0,1);pos++;return Assign(b,Binary(op,b.Value,Expr()));
        }
        if(Word=="async" && tokens[pos+1].Word=="fn")pos++;
        if (Take("fn")) {
            if (!top) Fail("Define functions at the top level.");
            definitions.Add(pos); Name(); Parameters(); Lines(); Need("{");
            int opening=pos-1;
            int depth=1;
            while (depth>0) {
                if (Word=="") Fail("Missing closing brace.",opening,"Close this function with '}'.");
                if (Word=="{") depth++;
                if (Word=="}") depth--;
                pos++;
            }
            return E.Empty();
        }
        if (Take("set")) {
            if(tokens[pos+1].Word=="from" && tokens[pos+2].Word!="" && tokens[pos+2].Word!="\n" && tokens[pos+2].Word!="}") return Loop(false);
            return Set();
        }
        if(Word=="input" && tokens[pos+1].Word!="(" && tokens[pos+1].Word!="from" && tokens[pos+1].Word!="in") {
            int inputLine=Line; pos++;
            if(End) Fail("Which variable should receive the input?",pos-1,"Example: input name \"Your name? \"");
            var reads=new List<E>();
            while(!End) {
                string targetName=Name();
                var binding=Find(targetName);
                if(binding!=null && binding.Locked) Fail("Cannot change a ct value.",pos-1);
                string prompt="";
                if(Word.StartsWith("\"")) { prompt=StringValue(Word); pos++; }
                E read=Method("Call",E.Constant("input"),E.NewArrayInit(typeof(object),Box(E.Constant(prompt))),E.Constant(inputLine));
                reads.Add(binding==null ? Declare(targetName,read,false) : Assign(binding,read));
            }
            return E.Block(reads);
        }
        if (Take("repeat")) return Loop(false,true);
        if (Word=="increase" || Word=="decrease") {
            string op=tokens[pos++].Word=="increase" ? "+" : "-";
            var binding=Require(Name());
            E amount=Take("by") ? Expr() : E.Constant(1d);
            return Assign(binding,Binary(op,binding.Value,amount));
        }
        if (Take("assert")) {
            E test=Bool(Expr());
            E message=Take(",") ? Box(Expr()) : Box(E.Constant("Assertion failed."));
            return E.IfThen(E.Not(test),Call("Raise",message));
        }
        if (Take("throw")) return Call("Raise",Box(Expr()));
        if (Take("try")) {
            E attempt=Block();
            Lines(); Need("catch");
            string problem=Name();
            var error=E.Parameter(typeof(Exception));
            scopes.Push(new Scope());
            E setup=Declare(problem,E.Property(error,"Message"),true);
            E rescue=Block();
            var handler=E.Block(scopes.Pop().Locals,E.Assign(E.Field(state,"FailedFunction"),E.Constant(null,typeof(string))),setup,rescue);
            return E.TryCatch(attempt,E.Catch(typeof(OperationCanceledException),E.Rethrow()),E.Catch(error,handler));
        }
        if (Take("print")) {
            var writes=new List<E>();
            while (!End) { writes.Add(Method("Print",Box(Expr(0,true)))); Take(","); }
            return E.Block(writes);
        }
        if (Take("if")) return Condition();
        if (Take("while")) return Loop(true);
        if (Take("for")) { if (Word=="each" && tokens[pos+1].Word!="in" && tokens[pos+1].Word!="from") pos++; return Loop(false); }
        if (tokens[pos+1].Word=="from" || tokens[pos+1].Word=="in") return Loop(false);
        if (Take("return")) {
            if (result==null) Fail("Return belongs inside a function.");
            if(End)return E.Return(result,Empty());
            var returns=new List<E>{Expr()};while(Take(","))returns.Add(Expr());
            return E.Return(result,returns.Count==1 ? Box(returns[0]) : Box(Call("Make",ArrayOf(returns))));
        }
        if (Word=="break" || Word=="continue") {
            if (exit==null) Fail(Word+" needs a loop.");
            return E.Goto(tokens[pos++].Word=="break" ? exit : next);
        }
        int line=Line;
        string name=Name();
        if(Word!="(" && !runtime.Arity.ContainsKey(name))
            Fail("Unknown instruction '"+name+"'.",pos-1,Suggest(name,
                new[]{"print","set","repeat","for","if","while","return","fn","increase","decrease","assert","throw"},
                "Use set to assign a value, or call a function with parentheses."));
        Need("(");
        return Invoke(name,line);
    }
    List<E> Statements(bool top) {
        var body=new List<E>();
        Lines();
        while (Word!="" && (top || Word!="}")) {
            runtime.Poll();
            runtime.Line=Line;
            body.Add(Mark(Line));
            if(!worker && runtime.Profile!=null)body.Add(Method("Hit",E.Constant(Line)));
            if(!worker && runtime.Watch!=null){
                var vars=scopes.SelectMany(s=>s.Names).GroupBy(p=>p.Key).Select(g=>g.First()).ToList();
                body.Add(Method("Probe",E.Constant(Line),E.Constant(vars.Select(p=>p.Key).ToArray()),ArrayOf(vars.Select(p=>p.Value.Local.Type==typeof(Slot)?(E)E.Condition(E.ReferenceEqual(p.Value.Local,E.Constant(null,typeof(Slot))),Empty(),p.Value.Value):p.Value.Value).ToList())));
            }
            body.Add(Statement(top));
            if (!End) Fail("Start the next instruction on a new line.");
            Lines();
        }
        int jump=body.FindIndex(e=>e.NodeType==ExpressionType.Goto);
        if(jump>=0)body.RemoveRange(jump+1,body.Count-jump-1);
        body.Add(E.Empty());
        return body;
    }
    E Block() {
        Enter(); Lines(); Need("{");
        int opening=pos-1;
        scopes.Push(new Scope());
        var body=Statements(false);
        if (!Take("}")) Fail("Missing closing brace.",opening,"Close this block with '}'.");
        nesting--;
        return E.Block(scopes.Pop().Locals,body);
    }
    E Function(int offset) {
        pos=offset;
        string name=Name();
        var parameters=Parameters();
        worker=workers.Contains(name);
        var global=worker?scopes.Pop():null;
        var args=E.Parameter(typeof(object[]),"args");
        scopes.Push(new Scope());
        var instructions=new List<E>();
        for (int i=0;i<parameters.Count;i++)
            instructions.Add(Declare(parameters[i],native ? Number(E.ArrayIndex(args,E.Constant(i))) : E.ArrayIndex(args,E.Constant(i)),false));
        result=E.Label(typeof(object));
        instructions.Add(Block());
        instructions.Add(E.Label(result,Empty()));
        result=null;
        var body=E.Block(scopes.Pop().Locals,instructions);
        if(worker){worker=false;scopes.Push(global);return E.Assign(E.Property(E.Field(state,"Workers"),"Item",E.Constant(name)),E.Lambda<Func<Runtime,object[],object>>(body,state,args));}
        var lambda=E.Lambda<Func<object[],object>>(body,args);
        return E.Assign(E.Property(E.Field(state,"Functions"),"Item",E.Constant(name)),lambda);
    }
    BlockExpression Build() {
        worker=false;pos=nesting=0; next=exit=result=null;
        scopes.Clear(); definitions.Clear(); arithmetic.Clear();remainders.Clear();counters.Clear();
        scopes.Push(new Scope());
        var main=Statements(true);
        var setup=definitions.Select(Function).ToList();
        if(runtime.Imports.Contains("audio"))main=new List<E>{E.TryFinally(E.Block(main),Method("FinishSound"))};
        if(workers.Count>0)main=new List<E>{E.TryFinally(E.Block(main),Method("FinishJobs"))};
        if(runtime.Imports.Contains("windows") || runtime.Imports.Contains("graphics")) setup.Add(E.TryFinally(E.Block(main),Method("FinishWindows")));
        else setup.AddRange(main);
        return E.Block(Local.Locals,setup);
    }
    public BlockExpression NativeTree() {
        native=true;
        if(workers.Count>0)Fail("Use Run for async functions.");
        if(boxed || tokens.Any(t=>t.Word=="&") || runtime.Imports.Contains("windows")) Fail("Pointers and windows need the full Kaze runtime.");
        try { return Build(); }
        catch(DynamicRequired) { Fail("A variable changes type. Use Run for dynamic programs."); throw; }
    }
    public Action<Runtime> Compile() {
        for(int pass=0;;pass++) {
            try { return E.Lambda<Action<Runtime>>(Build(),state).Compile(); }
            catch(DynamicRequired) {
                // Widen just the conflicting local names on the next pass.
                if(boxed) throw;
                if(pass>=7 || dynamicNames.Count==0) boxed=true;
            }
        }
    }
}

