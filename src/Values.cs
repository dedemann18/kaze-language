using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;

// Numeric lists stay packed until a reference escapes or a different type
// is inserted. Once exposed, cells survive growth, removal and snapshots.
sealed class Values : IEnumerable<Slot> {
    static readonly double[] Empty=new double[0];
    internal double[] Data;
    List<Slot> cells;
    int count;
    public int Count { get { return cells==null ? count : cells.Count; } }
    public Values(int capacity=0) { Data=capacity==0 ? Empty : new double[capacity]; }
    public static Values Mixed(int capacity) {
        return new Values {Data=null,cells=new List<Slot>(capacity)};
    }
    public Values(double[] owned) { Data=owned; count=owned.Length; }
    static readonly Lazy<Vector<double>> LaneOffsets=new Lazy<Vector<double>>(()=>{
        var a=new double[Vector<double>.Count];
        for(int i=0;i<a.Length;i++)a[i]=i;
        return new Vector<double>(a);
    });
    // The compiler only selects this for a unit-step range whose sole
    // operation is appending its index, or a loop-invariant numeric local.
    public bool AppendRange(Runtime rt,double first,double last,bool indices,double constant) {
        if(first>last) return true;
        if(Data==null || last-first>=1000000) return false;
        int length=(int)(last-first)+1;
        rt.Poll();
        Reserve(length);
        int i=0;
        if(Vector.IsHardwareAccelerated && length>=Vector<double>.Count) {
            int width=Vector<double>.Count;
            var value=indices ? new Vector<double>(first)+LaneOffsets.Value : new Vector<double>(constant);
            var stride=new Vector<double>(width);
            for(;i<=length-width;i+=width) {
                if((i&16383)==0) rt.Poll();
                value.CopyTo(Data,count+i);
                if(indices)value+=stride;
            }
        }
        for(;i<length;i++) {
            if((i&16383)==0)rt.Poll();
            Data[count+i]=indices ? first+i : constant;
        }
        count+=length;
        return true;
    }
    public void Reserve(double extra) {
        if(Data==null || extra<=0 || extra>1000000) return;
        int n=checked(count+(int)extra);
        if(n>Data.Length) Array.Resize(ref Data,Math.Max(n,Data.Length*2));
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public double Append(double value) {
        if(Data==null) {cells.Add(new Slot(value,false));return cells.Count;}
        if(count==Data.Length) Array.Resize(ref Data,Math.Max(8,count*2));
        Data[count++]=value;
        return count;
    }
    public double Add(object value) {
        if(value is double) return Append((double)value);
        Cells().Add(new Slot(value,false));
        return cells.Count;
    }
    public List<Slot> Cells() {
        if(cells==null) {
            var tmp=new List<Slot>(Math.Max(count,Data.Length));
            for(int i=0;i<count;i++) tmp.Add(new Slot(Data[i],false));
            cells=tmp;
            Data=null;
        }
        return cells;
    }
    public object Read(int i) {return Data!=null ? (object)Data[i] : cells[i].Value;}
    public double Number(int i) {return Data!=null ? Data[i] : Runtime.Num(cells[i].Value);}
    public void Set(int i,object value) {
        if(Data!=null && value is double) Data[i]=(double)value;
        else Cells()[i].Set(value);
    }
    public void RemoveAt(int i) {
        if(cells!=null) cells.RemoveAt(i);
        else { count--; if(i<count) Array.Copy(Data,i+1,Data,i,count-i); }
    }
    public void Clear() { if(cells!=null) cells.Clear(); else count=0; }
    public double[] SelectNumbers() { var a=new double[Count]; for(int i=0;i<Count;i++) a[i]=Number(i); return a; }
    public Values Portion(int start,int length) {
        length=Math.Max(0,length);
        if(Data!=null) {
            var result=new double[length];
            Array.Copy(Data,start,result,0,length);
            return new Values(result);
        }
        var copy=new Values(length);
        for(int i=0;i<length;i++) copy.Add(Read(start+i));
        return copy;
    }
    public Values Reordered(bool reverse) {
        var copy=Portion(0,Count);
        if(copy.Data!=null) {
            if(reverse) Array.Reverse(copy.Data); else Array.Sort(copy.Data);
        } else if(reverse) copy.cells.Reverse();
        else copy.cells.Sort((x,y)=>Runtime.Compare(x.Value,y.Value));
        return copy;
    }
    public int FindIndex(Predicate<Slot> predicate) {
        int i=0;
        foreach(var cell in this) { if(predicate(cell)) return i; i++; }
        return -1;
    }
    public IEnumerator<Slot> GetEnumerator() {
        if(cells!=null) return cells.GetEnumerator();
        return ReadCells().GetEnumerator();
    }
    IEnumerable<Slot> ReadCells() {
        for(int i=0;i<count;i++) yield return new Slot(Read(i),false);
    }
    IEnumerator IEnumerable.GetEnumerator() {return GetEnumerator();}
}

sealed partial class Runtime {
    public static double[] NumericSnapshot(object source) {return ListOf(source).SelectNumbers();}
    public static double PushNumber(Values list,double value) {return list.Append(value);}
    public static int ListIndex(Values list,double index) {
        if(index<0 || index>=list.Count) throw new Exception("Index "+index+" is outside this list of length "+list.Count+".");
        return (int)Whole(index);
    }
    public void StoreAt(object source,object key,object value) {
        var list=source as Values;
        if(list==null) At(source,key).Set(value);
        else list.Set(ListIndex(list,Num(key)),value);
    }
    public object ReadAt(object v,object key) {
        var items=v as Values;
        return items==null ? At(v,key).Value : items.Read(ListIndex(items,Num(key)));
    }
    // A single, pure addition per iteration has no mutation or aliasing
    // hazards. Keep the original addition order and restore partial progress
    // when an error is caught by the script.
    public bool FoldNumbers(object source,ref object accumulator,int line) {
        var list=source as Values;
        if(list==null || list.Data==null || !(accumulator is double)) return false;
        Line=line;
        var data=list.Data;
        double total=(double)accumulator;
        // Preserve sequential addition. An overflow cannot become finite again.
        // Replay only the failing chunk to recover the exact partial accumulator.
        int n=list.Count;
        for(int start=0;start<n;) {
            Poll();
            int end=start+Math.Min(n-start,16384);
            double previous=total;
            for(int i=start;i<end;i++)total+=data[i];
            if(double.IsInfinity(total)||double.IsNaN(total)){
                for(int i=start;i<end;i++){
                    accumulator=previous;
                    previous=Finite(previous+data[i]);
                }
            }
            start=end;
        }
        accumulator=total;
        return true;
    }

    // Only independent lanes are combined in parallel. Scalar tails and
    // horizontal reductions keep the same rounding and overflow rules.
    public static int SimdWidth() {return Vector.IsHardwareAccelerated ? Vector<double>.Count : 1;}
    public double VectorMetric(string op,object left,object right) {
        var a=ListOf(left);
        var b=op=="magnitude" ? a : ListOf(right);
        if(a.Count!=b.Count) throw new Exception("Use vectors of equal length.");
        bool distance=op=="vectorDistance";
        double sum=0;
        int i=0,n=a.Count;
        if(Vector.IsHardwareAccelerated && a.Data!=null && b.Data!=null) {
            int width=Vector<double>.Count;
            for(;i<=n-width;i+=width) {
                if((i&16383)==0) Poll();
                var x=new Vector<double>(a.Data,i);
                var y=new Vector<double>(b.Data,i);
                var diff=x-y;
                var products=distance ? diff*diff : x*y;
                for(int lane=0;lane<width;lane++) sum+=products[lane];
            }
        }
        for(;i<n;i++) {
            if((i&16383)==0) Poll();
            double x=a.Number(i),y=b.Number(i);
            sum+=distance ? (x-y)*(x-y) : x*y;
        }
        return Finite(op=="dot" ? sum : Math.Sqrt(sum));
    }
    public Values VectorOp(string op,object left,object right) {
        var a=ListOf(left);
        var b=op=="scale" ? null : ListOf(right);
        int n=a.Count;
        if(b!=null && b.Count!=n) throw new Exception("Use vectors of equal length.");
        var result=new double[n];
        double factor=b==null && n>0 ? Num(right) : 0;
        int i=0;
        if(Vector.IsHardwareAccelerated && a.Data!=null && (b==null || b.Data!=null)) {
            int width=Vector<double>.Count;
            var scalar=new Vector<double>(factor);
            var limit=new Vector<double>(double.MaxValue);
            bool add=op=="vectorAdd";
            for(;i<=n-width;i+=width) {
                if((i&16383)==0) Poll();
                var x=new Vector<double>(a.Data,i);
                var y=b==null ? scalar : new Vector<double>(b.Data,i);
                var z=b==null ? x*y : add ? x+y : x-y;
                if(!Vector.LessThanOrEqualAll(Vector.Abs(z),limit)) throw new Exception("Expected a finite number.");
                z.CopyTo(result,i);
            }
        }
        for(;i<n;i++) {
            if((i&16383)==0) Poll();
            double x=a.Number(i);
            result[i]=Finite(b==null ? x*factor : op=="vectorAdd" ? x+b.Number(i) : x-b.Number(i));
        }
        return new Values(result);
    }
}
